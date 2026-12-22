using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Terminal;
using sutty.UI.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

/// <summary>
/// Launch requests and their results. A request is one caller's connection: it owns
/// at most one tab, and its result is decided by that tab alone. The window that
/// shows the tab can outlive any request, and other tabs and transfers are not
/// touched when one request ends.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>One launch request: its tab, its connection attempt and its exit code.</summary>
    private sealed class LaunchRun
    {
        private readonly TaskCompletionSource<int> _completed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _exitCode;

        public LaunchRun(bool local)
        {
            Local = local;
            // A request from another process starts as "not reached". This process's
            // own request starts from whatever the process already reports.
            _exitCode = local ? Environment.ExitCode : LaunchExit.Cancelled;
        }

        /// <summary>The request came from this process's own command line.</summary>
        public bool Local { get; }
        public InteractiveLaunch? Interactive { get; set; }
        public CancellationTokenSource? Connect { get; set; }
        public TabViewItem? Tab { get; set; }
        public Task<int> Completed => _completed.Task;

        public int ExitCode
        {
            get => Volatile.Read(ref _exitCode);
            set
            {
                Volatile.Write(ref _exitCode, value);
                if (Local) Environment.ExitCode = value;
            }
        }

        /// <summary>Reports the result once. Later calls change nothing.</summary>
        public void Complete() => _completed.TrySetResult(ExitCode);
    }

    private readonly Dictionary<TabViewItem, LaunchRun> _launchRuns = [];

    // One request at a time shows its prompts and opens its tab. The request doing so
    // is the one every exit-code write below refers to.
    private readonly SemaphoreSlim _launchGate = new(1, 1);
    private LaunchRun? _openingRun;

    // Requests received from other processes that have not started opening yet.
    private int _waitingLaunches;

    // The window exists only to show callers' tabs. It was started by a launch, not by the user.
    private readonly bool _hostOnly;

    // The window closes with its last caller-owned tab: a host-only window, or the
    // window of a process that handles its own launch arguments.
    private readonly bool _launchWindow;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _idleHostTimer;

    // Completed when the window can show prompts. A request that arrives while the
    // window is still being created waits for this instead of being turned away.
    private readonly TaskCompletionSource _windowReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The exit code of the request that is opening, or of this process when none is.</summary>
    private int LaunchExitCode
    {
        get => _openingRun?.ExitCode ?? Environment.ExitCode;
        set
        {
            if (_openingRun is { } run) run.ExitCode = value;
            else Environment.ExitCode = value;
        }
    }

    /// <summary>Ties the tab being created to the request that asked for it.</summary>
    private void AdoptLaunchTab(TabViewItem tab)
    {
        if (_openingRun is not { Tab: null } run) return;
        run.Tab = tab;
        _launchRuns[tab] = run;
    }

    /// <summary>
    /// Opens one request and leaves its result with its tab. When no tab remains for
    /// it, the result is final and is reported at once.
    /// </summary>
    private async Task RunLaunchAsync(
        LaunchRun run, sutty.Command.SuttyLaunchRequest request, Action? entered = null)
    {
        await _launchGate.WaitAsync();
        try
        {
            entered?.Invoke();
            if (_windowClosing) return;
            _openingRun = run;
            if (request.Action is sutty.Command.SuttyLaunchAction.OpenSsh or
                sutty.Command.SuttyLaunchAction.LoadSshProfile)
                run.ExitCode = LaunchExit.Cancelled;
            await HandleLaunchRequestAsync(request);
        }
        finally
        {
            if (ReferenceEquals(_openingRun, run)) _openingRun = null;
            _launchGate.Release();
            if (run.Tab is not { } tab || !TitleTabs.TabItems.Contains(tab))
            {
                if (run.Tab is { } gone) _launchRuns.Remove(gone);
                run.Complete();
            }
        }
    }

    /// <summary>Entry point for <see cref="SingleWindowLaunch.Listen"/>. Safe to call from any thread.</summary>
    public Task<int> HandleForwardedLaunchAsync(
        string executablePath, string[] arguments, Func<Task<bool>> acknowledge)
    {
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = DispatcherQueue.TryEnqueue(async () =>
        {
            if (!_windowClosing && Content?.XamlRoot is null)
            {
                try { await _windowReady.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (TimeoutException) { /* Reported as busy below. */ }
            }
            if (_windowClosing || Content?.XamlRoot is null)
            {
                result.TrySetResult(SingleWindowLaunch.Busy);
                return;
            }
            // Same validation as a normal start, with the caller's own executable role.
            var request = sutty.Command.SuttyLaunchRequestParser.ParseForExecutable(executablePath, arguments);
            if (!SingleWindowLaunch.CanForward(request))
            {
                result.TrySetResult(SingleWindowLaunch.Declined);
                return;
            }

            var run = new LaunchRun(local: false);
            _waitingLaunches++;
            var waiting = true;
            var acknowledged = false;
            try
            {
                // Received. From here the caller never opens a window of its own,
                // however long an earlier request keeps the user at a prompt.
                if (!await acknowledge()) return;
                acknowledged = true;
                // Delivered off the UI thread, so it still arrives while the window closes.
                _ = run.Completed.ContinueWith(done => result.TrySetResult(done.Result), TaskScheduler.Default);
                BringWindowToFront();
                await RunLaunchAsync(run, request, () =>
                {
                    _waitingLaunches--;
                    waiting = false;
                });
            }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                // For example another dialog was already open in this window.
                Debug.WriteLine($"Forwarded launch failed: {error.GetType().Name}");
                if (run.Tab is null) run.ExitCode = LaunchExit.Cancelled;
            }
            finally
            {
                if (waiting) _waitingLaunches--;
                if (run.Tab is not { } tab || !TitleTabs.TabItems.Contains(tab)) run.Complete();
                // The caller went away before it was told the request was received.
                if (!acknowledged) result.TrySetResult(SingleWindowLaunch.Declined);
                CloseIdleHost();
            }
        });
        if (!queued) result.TrySetResult(SingleWindowLaunch.Busy);
        return result.Task;
    }

    private void CompleteLaunchRuns()
    {
        foreach (var run in _launchRuns.Values.ToArray()) run.Complete();
        _launchRuns.Clear();
        _openingRun?.Complete();
    }

    private void StartIdleHostTimer()
    {
        _idleHostTimer = DispatcherQueue.CreateTimer();
        _idleHostTimer.Interval = TimeSpan.FromSeconds(30);
        _idleHostTimer.IsRepeating = false;
        _idleHostTimer.Tick += (_, _) => CloseIdleHost();
        _idleHostTimer.Start();
    }

    /// <summary>A host-only window with no tab and no request on its way has nothing left to show.</summary>
    private void CloseIdleHost()
    {
        if (!_hostOnly || _windowClosing || _waitingLaunches > 0 || _openingRun is not null ||
            TitleTabs.TabItems.Count > 0)
            return;
        _ = RequestWindowCloseAsync(userInitiated: false);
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
