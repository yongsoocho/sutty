using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Models;
using sutty.Core.Sessions;
using sutty.Core.Terminal;
using sutty.UI.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

/// <summary>
/// Requests forwarded from later launches. Each one opens its own new tab in this
/// window, including a repeat of the same target. Existing tabs and transfers are
/// not touched, and this process's own exit code is never changed by them.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class ForwardedLaunch
    {
        public TaskCompletionSource<int> Exit { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool Opened;
        public volatile bool Failed;

        public void Observe(TerminalState state)
        {
            if (state == TerminalState.Open) Opened = true;
            else if (state == TerminalState.Failed) Failed = true;
        }

        public int Code => Opened ? LaunchExit.Success : Failed ? LaunchExit.Connection : LaunchExit.Cancelled;
    }

    private readonly Dictionary<TabViewItem, ForwardedLaunch> _forwardedLaunches = [];

    // One launch at a time opens its prompts and its tab, so a request is never
    // matched to another request's tab. This window's own startup launch holds it too.
    private readonly SemaphoreSlim _launchGate = new(1, 1);

    /// <summary>Entry point for <see cref="SingleWindowLaunch.Listen"/>. Safe to call from any thread.</summary>
    public Task<int> HandleForwardedLaunchAsync(
        string executablePath, string[] arguments, Func<Task<bool>> acknowledge)
    {
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = DispatcherQueue.TryEnqueue(async () =>
        {
            try { result.TrySetResult(await OpenForwardedLaunchAsync(executablePath, arguments, acknowledge)); }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                Debug.WriteLine($"Forwarded launch failed: {error.GetType().Name}");
                result.TrySetResult(LaunchExit.Connection);
            }
        });
        if (!queued) result.TrySetResult(SingleWindowLaunch.Declined);
        return result.Task;
    }

    private async Task<int> OpenForwardedLaunchAsync(
        string executablePath, string[] arguments, Func<Task<bool>> acknowledge)
    {
        if (_windowClosing || Content?.XamlRoot is null) return SingleWindowLaunch.Declined;
        // Same validation as a normal start, with the caller's own executable role.
        var request = sutty.Command.SuttyLaunchRequestParser.ParseForExecutable(executablePath, arguments);
        if (!SingleWindowLaunch.CanForward(request)) return SingleWindowLaunch.Declined;

        var launch = new ForwardedLaunch();
        await _launchGate.WaitAsync();
        try
        {
            if (_windowClosing) return SingleWindowLaunch.Declined;
            var open = PrepareForwardedLaunch(request, launch);
            // Anything this window cannot resolve is shown by the caller's own process.
            if (open is null || !await acknowledge()) return SingleWindowLaunch.Declined;

            BringWindowToFront();
            var before = TitleTabs.TabItems.OfType<TabViewItem>().ToHashSet();
            try { await open(); }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                // For example another dialog was already open in this window.
                Debug.WriteLine($"Forwarded launch did not open: {error.GetType().Name}");
            }

            var tab = TitleTabs.TabItems.OfType<TabViewItem>().FirstOrDefault(item => !before.Contains(item));
            if (tab is null) return launch.Code; // Cancelled, refused or failed before a tab existed.
            if (tab.DataContext is SessionView view)
            {
                // A failed SSH tab stays for the user to review or reconnect.
                if (view.Session.State != SessionState.Connected) return LaunchExit.Connection;
                launch.Opened = true;
            }
            else if (tab.DataContext is LocalTerminalView local)
            {
                launch.Observe(local.Terminal.TerminalState);
            }
            _forwardedLaunches[tab] = launch;
        }
        finally { _launchGate.Release(); }
        return await launch.Exit.Task;
    }

    /// <summary>
    /// Resolves the request without showing anything. Null means this window does not
    /// take it and the caller reports it in its own process, as it did before.
    /// </summary>
    private Func<Task>? PrepareForwardedLaunch(sutty.Command.SuttyLaunchRequest request, ForwardedLaunch launch)
    {
        if (request.Telnet is { } telnet)
            return () => OpenTelnetLaunchAsync(telnet, launchOwned: false, launch.Observe);

        if (request.Target is { } target)
        {
            var draft = new SshConnectionInfo
            {
                Host = target.Host, Port = target.Port, Username = target.Username,
                Mode = request.Mode, InitialRemotePath = request.InitialRemotePath,
                AuthMethod = target.AuthMethod, PrivateKeyPath = target.KeyPath,
                PortForwardings = [.. target.Forwardings], RequiredHostKey = target.RequiredHostKey,
                SaveProfile = false,
            };
            return () => OpenLaunchDraftAsync(draft, "", launchOwned: false);
        }

        try
        {
            var sshOnly = request.Action == sutty.Command.SuttyLaunchAction.LoadSshProfile;
            var profile = ResolveLaunchProfile(request.SavedHostReference, sshOnly, out var ambiguous);
            if (sshOnly)
            {
                var transient = sutty.Command.PuttySessionLookup.Find(request.SavedHostReference, request.Overrides);
                if (transient != null)
                {
                    if (profile != null || ambiguous) return null;
                    var loaded = _connectionWorkflow.LoadSavedHostDraft(
                        CreateHostInfo(transient), request.Overrides?.RequiredHostKey, transient.TryAgentBeforePassword);
                    if (!loaded.RouteProfile.CanConnect || loaded.SavedDataReadFailed) return null;
                    return () => OpenLaunchDraftAsync(loaded.Draft, "", launchOwned: false);
                }
                // Never send a saved vault credential to an overridden endpoint.
                if (request.Overrides != null) return null;
            }
            if (profile is null || profile.IsExternalCommand) return null;
            return () => OpenHistoryDraftAsync(CreateHostInfo(profile));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                      Microsoft.Data.Sqlite.SqliteException or ArgumentException or
                                      InvalidDataException)
        {
            Debug.WriteLine($"Forwarded saved session lookup failed: {error.GetType().Name}");
            return null;
        }
    }

    private void CompleteForwardedLaunch(TabViewItem tab)
    {
        if (_forwardedLaunches.Remove(tab, out var launch))
            launch.Exit.TrySetResult(launch.Code);
    }

    private void CompleteForwardedLaunches()
    {
        foreach (var tab in _forwardedLaunches.Keys.ToArray())
            CompleteForwardedLaunch(tab);
    }

    private void BringWindowToFront()
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(handle)).Presenter is
            OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
        SetForegroundWindow(handle);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
