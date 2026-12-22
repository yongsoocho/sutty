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
        public TabViewItem? Tab;

        public void Observe(TerminalState state)
        {
            if (state == TerminalState.Open) Opened = true;
            else if (state == TerminalState.Failed) Failed = true;
        }

        public void Observe(SessionState state)
        {
            if (state == SessionState.Connected) Opened = true;
            else if (state == SessionState.Failed) Failed = true;
        }

        public int Code => Opened ? LaunchExit.Success : Failed ? LaunchExit.Connection : LaunchExit.Cancelled;
    }

    private readonly Dictionary<TabViewItem, ForwardedLaunch> _forwardedLaunches = [];

    // The request whose tab is being opened. Set only while it holds the launch gate.
    private ForwardedLaunch? _openingForwardedLaunch;

    /// <summary>
    /// Ties the tab being created to the forwarded request that asked for it, from the
    /// moment the tab exists. A session that connects and ends at once is still seen.
    /// </summary>
    private void AdoptForwardedTab(TabViewItem tab)
    {
        if (_openingForwardedLaunch is not { Tab: null } launch) return;
        launch.Tab = tab;
        _forwardedLaunches[tab] = launch;
        if (tab.DataContext is SessionView view)
        {
            view.Session.StateChanged += (_, state) => launch.Observe(state);
            launch.Observe(view.Session.State);
        }
        else if (tab.DataContext is LocalTerminalView local)
        {
            local.Terminal.TerminalStateChanged += (_, state) => launch.Observe(state);
            launch.Observe(local.Terminal.TerminalState);
        }
    }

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
            try
            {
                var exit = await OpenForwardedLaunchAsync(executablePath, arguments, acknowledge);
                // The result is delivered off the UI thread, so it still reaches the
                // caller while this window is closing.
                _ = exit.ContinueWith(
                    done => result.TrySetResult(done.IsCompletedSuccessfully ? done.Result : LaunchExit.Connection),
                    TaskScheduler.Default);
            }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                Debug.WriteLine($"Forwarded launch failed: {error.GetType().Name}");
                result.TrySetResult(LaunchExit.Connection);
            }
        });
        if (!queued) result.TrySetResult(SingleWindowLaunch.Declined);
        return result.Task;
    }

    /// <summary>Opens the tab and returns the task that completes with the caller's exit code.</summary>
    private async Task<Task<int>> OpenForwardedLaunchAsync(
        string executablePath, string[] arguments, Func<Task<bool>> acknowledge)
    {
        var declined = Task.FromResult(SingleWindowLaunch.Declined);
        if (_windowClosing || Content?.XamlRoot is null) return declined;
        // Same validation as a normal start, with the caller's own executable role.
        var request = sutty.Command.SuttyLaunchRequestParser.ParseForExecutable(executablePath, arguments);
        if (!SingleWindowLaunch.CanForward(request)) return declined;

        var launch = new ForwardedLaunch();
        await _launchGate.WaitAsync();
        try
        {
            if (_windowClosing) return declined;
            var open = PrepareForwardedLaunch(request, launch);
            // Anything this window cannot resolve is shown by the caller's own process.
            if (open is null || !await acknowledge()) return declined;

            BringWindowToFront();
            _openingForwardedLaunch = launch;
            try { await open(); }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                // For example another dialog was already open in this window.
                Debug.WriteLine($"Forwarded launch did not open: {error.GetType().Name}");
            }
            finally { _openingForwardedLaunch = null; }

            // Cancelled, refused or failed before a tab existed.
            if (launch.Tab is not { } tab) return Task.FromResult(launch.Code);
            // An SSH tab that never connected stays for the user to review or reconnect.
            // Its caller is released now with the connection-failure code.
            if (!launch.Opened && tab.DataContext is SessionView && _forwardedLaunches.Remove(tab))
                return Task.FromResult(LaunchExit.Connection);
            return launch.Exit.Task;
        }
        finally { _launchGate.Release(); }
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
