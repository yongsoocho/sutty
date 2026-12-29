using Microsoft.UI.Xaml.Controls;
using sutty.Core.Sessions;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class MainWindow
{
    private readonly Dictionary<TabViewItem, ShellTabLifetimeRegistration> _shellTabLifetimes = [];
    private readonly HashSet<TabViewItem> _closingShellTabs = [];
    private readonly Dictionary<TabViewItem, ShellTabLifetimePolicy> _pendingShellAutoCloses = [];
    private bool _processingShellAutoCloses;
    private bool _closedLastTab;

    // A tab opened for an external caller closes when its session ends, so the
    // caller's wait ends with it.
    private bool ShouldAutoClose(TabViewItem tab) =>
        _launchRuns.ContainsKey(tab) || SettingsService.Current.AutoCloseDisconnectedTabs;

    private void TrackShellTabLifetime(TabViewItem tab)
    {
        var policy = new ShellTabLifetimePolicy(
            remote: tab.DataContext is SessionView or LocalTerminalView { IsRemoteShell: true });
        EventHandler<byte[]> inputReceived = (_, data) => policy.ObserveInput(data);
        EventHandler<TerminalState> terminalChanged = (_, state) =>
        {
            policy.ObserveTerminal(state);
            DispatcherQueue.TryEnqueue(RefreshCapture);
            if (policy.HasEnded)
                DispatcherQueue.TryEnqueue(() => QueueEndedShellTab(tab, policy));
        };
        if (tab.DataContext is SessionView view)
        {
            var session = view.Session;
            policy.ObserveSession(session.State);
            policy.ObserveTerminal(session.TerminalState);
            EventHandler<SessionState> sessionChanged = (_, state) =>
            {
                policy.ObserveSession(state);
                if (policy.HasEnded)
                    DispatcherQueue.TryEnqueue(() => QueueEndedShellTab(tab, policy));
            };
            _shellTabLifetimes.Add(tab, new(policy, () =>
            {
                session.TerminalStateChanged -= terminalChanged;
                session.StateChanged -= sessionChanged;
                view.ChatTerminal.InputReceived -= inputReceived;
            }));
            view.ChatTerminal.InputReceived += inputReceived;
            session.TerminalStateChanged += terminalChanged;
            session.StateChanged += sessionChanged;
        }
        else if (tab.DataContext is LocalTerminalView local)
        {
            policy.ObserveTerminal(local.Terminal.TerminalState);
            _shellTabLifetimes.Add(tab, new(policy, () =>
            {
                local.Terminal.TerminalStateChanged -= terminalChanged;
                local.ChatTerminal.InputReceived -= inputReceived;
            }));
            local.ChatTerminal.InputReceived += inputReceived;
            local.Terminal.TerminalStateChanged += terminalChanged;
        }
    }

    private void QueueEndedShellTab(TabViewItem tab, ShellTabLifetimePolicy policy)
    {
        if (_windowClosing || !_panes.Contains(tab)) return;
        _pendingShellAutoCloses[tab] = policy;
        ResumePendingShellAutoCloses();
    }

    private void ResumePendingShellAutoCloses()
    {
        if (_processingShellAutoCloses || _closePromptOpen || _windowClosing || _pendingShellAutoCloses.Count == 0) return;
        _ = ProcessEndedShellTabsAsync();
    }

    private async Task ProcessEndedShellTabsAsync()
    {
        _processingShellAutoCloses = true;
        try
        {
            while (!_windowClosing && !_closePromptOpen && _pendingShellAutoCloses.Count > 0)
            {
                var (tab, policy) = _pendingShellAutoCloses.First();
                _pendingShellAutoCloses.Remove(tab);
                if (!_panes.Contains(tab) ||
                    !_shellTabLifetimes.TryGetValue(tab, out var registration) ||
                    !ReferenceEquals(registration.Policy, policy)) continue;
                var callerWaits = _launchRuns.TryGetValue(tab, out var run);
                if (!policy.TryRequestClose(ShouldAutoClose(tab), callerWaits))
                {
                    // The tab stays with its output, but whoever opened it need not wait for that.
                    if (callerWaits && policy.HasEnded)
                    {
                        EndInteractiveLaunch(run!);
                        run!.Complete();
                    }
                    continue;
                }
                // A concurrent manual close already owns the owner's recovery decision.
                if (!_closingShellTabs.Contains(tab)) await CloseShellTabAsync(tab, automatic: true);
            }
        }
        catch (Exception error)
        {
            // Retaining a stopped tab is safer than bypassing a failed recovery prompt.
            Debug.WriteLine($"Automatic shell-tab close failed: {error.GetType().Name}");
        }
        finally
        {
            _processingShellAutoCloses = false;
            if (!_windowClosing && !_closePromptOpen && _pendingShellAutoCloses.Count > 0)
                DispatcherQueue.TryEnqueue(ResumePendingShellAutoCloses);
        }
    }

    private void UntrackShellTab(TabViewItem tab)
    {
        _pendingShellAutoCloses.Remove(tab);
        if (_shellTabLifetimes.Remove(tab, out var registration)) registration.Unsubscribe();
    }

    private void StopTrackingShellTabs()
    {
        foreach (var tab in _shellTabLifetimes.Keys.ToArray()) UntrackShellTab(tab);
    }

    private sealed record ShellTabLifetimeRegistration(ShellTabLifetimePolicy Policy, Action Unsubscribe);

    private async Task CloseShellTabAsync(TabViewItem tab, bool automatic)
    {
        if (_closePromptOpen || _windowClosing || !_panes.Contains(tab) ||
            !_closingShellTabs.Add(tab)) return;
        try
        {
            // The last caller-owned tab uses the window's recovery prompt and bounded
            // shutdown. Never replace it with a local shell or close unrelated tabs.
            // In a window the user opened themselves, a caller's tab closes like any other.
            if (_launchWindow && _waitingLaunches == 0 && OpenTabs.Count == 1 &&
                _launchRuns.ContainsKey(tab))
            {
                await RequestWindowCloseAsync(userInitiated: !automatic);
                return;
            }
            // The user chose to leave with the last session. The window's own prompt and
            // bounded shutdown apply, and declining the prompt keeps the tab.
            if (LastSessionClosePolicy.ShouldCloseApplication(
                    SettingsService.Current.CloseApplicationWithLastSession, OpenTabs.Count,
                    _waitingLaunches + (_openingRun is null ? 0 : 1)))
            {
                await RequestWindowCloseAsync(userInitiated: !automatic);
                return;
            }
            if (tab.DataContext is SessionView pendingSession &&
                _sessionWorkspaces.TryGetValue(pendingSession, out var pendingWorkspace) &&
                !await ConfirmWorkspacesCloseAsync([pendingWorkspace]))
            {
                // Keep working means keep this owner, including a logout observed during
                // the manual prompt. Other ended tabs remain queued for their own review.
                _pendingShellAutoCloses.Remove(tab);
                if (_shellTabLifetimes.TryGetValue(tab, out var retainedLifetime))
                    retainedLifetime.Policy.TryRequestClose(ShouldAutoClose(tab));
                return;
            }

            // Dialogs can yield to settings, terminal restart, or another close request.
            if (_windowClosing || !_panes.Contains(tab) || (automatic &&
                (!ShouldAutoClose(tab) ||
                 !_shellTabLifetimes.TryGetValue(tab, out var lifetime) || !lifetime.Policy.HasEnded)))
            {
                if (tab.DataContext is SessionView retained && _sessionWorkspaces.TryGetValue(retained, out var retainedWorkspace))
                    retainedWorkspace.FileTree.SuspendAutomaticEdits(false);
                return;
            }

            // The caller waiting on this tab gets its result now. Other tabs keep theirs.
            if (_launchRuns.Remove(tab, out var endedRun))
            {
                EndInteractiveLaunch(endedRun);
                endedRun.Complete();
            }
            UntrackShellTab(tab);
            if (tab.DataContext is SessionView closingSession)
            {
                RememberFailedSupportContext(closingSession.Session, allowUnsequencedOverwrite: false);
                if (_sessionWorkspaces.TryGetValue(closingSession, out var closingWorkspace))
                    closingWorkspace.CancelTransfers(userInitiated: !automatic);
            }

            var activePane = _panes.ActivePane;
            var panesHadKeyboard = PanesHaveKeyboard();
            _panes.Remove(tab);
            if (OpenTabs.Count == 0) _closedLastTab = true;
            SyncPanes();

            if (OpenTabs.Count == 0 && _hostOnly)
            {
                // A window that exists only for callers leaves with its last tab,
                // unless another request is already on its way in.
                CloseIdleHost();
            }
            else if (OpenTabs.Count == 0)
            {
                // The window stays with no tab and starts no shell, whether the tab was closed
                // by hand or ended by itself (#199). Home offers the next connection.
                SelectNavigationItem("Home");
            }

            // A folded pane hands over to the one beside it, which keeps its own open tool.
            if (_panes.ActivePane != activePane) ShowActivatedPane();
            else SwitchSelectedSession();
            UpdateSessionArea();
            // The terminal that takes over was already on show, so it does not ask for the keyboard.
            if (panesHadKeyboard) QueueActivePaneFocus();
            QueueWorkspaceSnapshot();

            if (tab.DataContext is SessionView view)
            {
                view.AppShortcutRequested -= TerminalView_AppShortcutRequested;
                if (_sessionWorkspaces.Remove(view, out var workspace))
                {
                    workspace.SectionChanged -= SessionWorkspace_SectionChanged;
                    workspace.TerminalActivationRequested -= SessionWorkspace_TerminalActivationRequested;
                    _navigation.ForgetWorkspace(workspace.ViewModel);
                    try { await DetachAndCloseSessionAsync(workspace, userInitiated: !automatic).WaitAsync(TimeSpan.FromSeconds(10)); }
                    catch (TimeoutException) { Debug.WriteLine("Session cleanup is continuing after tab close."); }
                }
                else await ObserveCloseOperationAsync(_sessions.CloseAsync(view.Session));
            }
            else if (tab.DataContext is LocalTerminalView localView)
            {
                localView.AppShortcutRequested -= TerminalView_AppShortcutRequested;
                ReleaseLocalFileBrowser(localView);
                await ObserveCloseOperationAsync(localView.CloseAsync());
            }
        }
        finally { _closingShellTabs.Remove(tab); }
    }
}
