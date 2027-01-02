using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.Controls;
using sutty.UI.Helpers;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;

namespace sutty.UI.Views;

/// <summary>
/// Split panes. <see cref="PaneWorkspace{TTab}"/> decides where every tab belongs and
/// <see cref="SyncPanes"/> makes the window match it. Sessions are only shown elsewhere:
/// nothing here opens, closes, or restarts one.
/// </summary>
public sealed partial class MainWindow
{
    private const string TabDragKey = "Sutty.PaneTab";

    private readonly PaneWorkspace<TabViewItem> _panes = new();
    private readonly PaneTabDrag<TabViewItem> _tabDrag;
    private readonly Dictionary<int, PaneView> _paneViews = [];
    private Action? _endTabDrag;
    private DispatcherQueueTimer? _paneNoticeTimer;
    private bool _holdingPaneFocus;
    private int _paneFocusVersion;

    /// <summary>The active pane's selected tab. Null while an empty pane is active.</summary>
    private TabViewItem? SelectedTab => _panes.ActiveTab;

    private IReadOnlyList<TabViewItem> OpenTabs => _panes.AllTabs;

    private PaneView ActivePaneView => _paneViews[_panes.ActivePane];

    private void InitializePanes()
    {
        PaneArea.ArrangementProvider = _panes.Arrange;
        _paneNoticeTimer = DispatcherQueue.CreateTimer();
        _paneNoticeTimer.Interval = TimeSpan.FromSeconds(3);
        _paneNoticeTimer.IsRepeating = false;
        _paneNoticeTimer.Tick += (_, _) => PaneNotice.Visibility = Visibility.Collapsed;
        SyncPanes();
    }

    private SessionWorkspaceView? WorkspaceOf(TabViewItem? tab) =>
        tab?.DataContext is SessionView session && _sessionWorkspaces.TryGetValue(session, out var workspace)
            ? workspace : null;

    private static TerminalRendererControl? TerminalOf(TabViewItem? tab) => tab?.DataContext switch
    {
        SessionView ssh => ssh.ChatTerminal,
        LocalTerminalView local => local.ChatTerminal,
        _ => null,
    };

    private void SelectTab(TabViewItem tab)
    {
        _panes.Select(tab);
        SyncPanes();
    }

    // ── 화면을 분할 상태에 맞추기 ──

    private void SyncPanes()
    {
        var suppressed = _suppressTabActivation;
        _suppressTabActivation = true;
        var changed = false;
        try
        {
            // A session can end while its tab is being dragged. Releasing its strip below also
            // stops the event that would have ended the drag.
            if (_tabDrag.CancelIfGone()) _endTabDrag?.Invoke();

            // Before anything is shown again: a terminal asks for the keyboard when it loads.
            var split = _panes.PaneCount > 1;
            var inputTarget = _tabDrag.IsActive ? null : ActiveTerminal();
            foreach (var tab in OpenTabs)
            {
                if (TerminalOf(tab) is { } terminal)
                {
                    terminal.AllowsFocus = _panes.PaneOf(tab) == _panes.ActivePane;
                    terminal.SetInputTarget(ReferenceEquals(terminal, inputTarget));
                    terminal.SetPaneNavigation(split);
                }
            }

            // A tab and its session have one parent at a time, so take everything out first.
            foreach (var (id, view) in _paneViews.ToArray())
            {
                var exists = _panes.HasPane(id);
                var tabs = exists ? _panes.TabsIn(id) : [];
                var content = exists ? ContentOf(_panes.SelectedIn(id)) : null;
                if (view.SessionContent is not null && !ReferenceEquals(view.SessionContent, content))
                {
                    HoldPaneFocus();
                    view.SessionContent = null;
                    changed = true;
                }
                foreach (var gone in view.Tabs.TabItems.OfType<TabViewItem>().Where(tab => !tabs.Contains(tab)).ToArray())
                    view.Tabs.TabItems.Remove(gone);
                if (exists) continue;
                HoldPaneFocus();
                PaneArea.Children.Remove(view);
                DetachPaneView(view);
                _paneViews.Remove(id);
                changed = true;
            }

            foreach (var id in _panes.PaneIds)
            {
                if (!_paneViews.TryGetValue(id, out var view))
                {
                    view = CreatePaneView(id);
                    _paneViews.Add(id, view);
                    PaneArea.Children.Add(view);
                    changed = true;
                }
                var tabs = _panes.TabsIn(id);
                for (var index = 0; index < tabs.Count; index++)
                {
                    if (index < view.Tabs.TabItems.Count && ReferenceEquals(view.Tabs.TabItems[index], tabs[index]))
                        continue;
                    view.Tabs.TabItems.Remove(tabs[index]);
                    view.Tabs.TabItems.Insert(index, tabs[index]);
                }
                var selected = _panes.SelectedIn(id);
                if (!ReferenceEquals(view.Tabs.SelectedItem, selected)) view.Tabs.SelectedItem = selected;
                var content = ContentOf(selected);
                if (!ReferenceEquals(view.SessionContent, content))
                {
                    HoldPaneFocus();
                    view.SessionContent = content;
                    changed = true;
                }
                view.ShowState(_shellState.IsSessionContentVisible, id == _panes.ActivePane,
                    _panes.PaneCount == 1, tabs.Count == 0, starting: !_closedLastTab);
            }

            if (changed) SyncBoundaries();
        }
        finally { _suppressTabActivation = suppressed; }
    }

    private object? ContentOf(TabViewItem? tab) => (object?)WorkspaceOf(tab) ?? tab?.DataContext;

    private void SyncBoundaries()
    {
        var boundaries = _panes.Arrange(PaneArea.ActualWidth, PaneArea.ActualHeight).Boundaries;
        var handles = PaneArea.Children.OfType<PaneBoundaryHandle>().ToArray();
        foreach (var handle in handles.Where(handle => boundaries.All(item => item.SplitId != handle.SplitId)))
        {
            handle.ResizeRequested -= Boundary_ResizeRequested;
            PaneArea.Children.Remove(handle);
        }
        foreach (var boundary in boundaries.Where(item => handles.All(handle => handle.SplitId != item.SplitId)))
        {
            var handle = new PaneBoundaryHandle(boundary);
            handle.ResizeRequested += Boundary_ResizeRequested;
            PaneArea.Children.Add(handle);
        }
        PaneArea.InvalidateMeasure();
        PaneArea.InvalidateArrange();
    }

    private void Boundary_ResizeRequested(object? sender, double firstExtent)
    {
        if (sender is not PaneBoundaryHandle handle ||
            !_panes.MoveBoundary(handle.SplitId, firstExtent, PaneArea.ActualWidth, PaneArea.ActualHeight))
            return;
        PaneArea.InvalidateMeasure();
        PaneArea.InvalidateArrange();
    }

    private PaneView CreatePaneView(int id)
    {
        var view = new PaneView(id);
        view.Tabs.AddTabButtonClick += Pane_AddTabButtonClick;
        view.Tabs.SelectionChanged += Pane_SelectionChanged;
        view.Tabs.TabCloseRequested += Pane_TabCloseRequested;
        view.Tabs.TabDragStarting += Pane_TabDragStarting;
        view.Tabs.TabStripDragOver += Pane_TabStripDragOver;
        view.Tabs.TabStripDrop += Pane_TabStripDrop;
        view.GotFocus += Pane_GotFocus;
        view.SplitMenuRequested += Pane_SplitMenuRequested;
        view.RemoveRequested += Pane_RemoveRequested;
        view.EmptyPaneTapped += Pane_EmptyPaneTapped;
        view.EmptyPaneDragOver += Pane_EmptyPaneDragOver;
        view.EmptyPaneDrop += Pane_EmptyPaneDrop;
        return view;
    }

    private void DetachPaneView(PaneView view)
    {
        view.Tabs.AddTabButtonClick -= Pane_AddTabButtonClick;
        view.Tabs.SelectionChanged -= Pane_SelectionChanged;
        view.Tabs.TabCloseRequested -= Pane_TabCloseRequested;
        view.Tabs.TabDragStarting -= Pane_TabDragStarting;
        view.Tabs.TabStripDragOver -= Pane_TabStripDragOver;
        view.Tabs.TabStripDrop -= Pane_TabStripDrop;
        view.GotFocus -= Pane_GotFocus;
        view.SplitMenuRequested -= Pane_SplitMenuRequested;
        view.RemoveRequested -= Pane_RemoveRequested;
        view.EmptyPaneTapped -= Pane_EmptyPaneTapped;
        view.EmptyPaneDragOver -= Pane_EmptyPaneDragOver;
        view.EmptyPaneDrop -= Pane_EmptyPaneDrop;
    }

    private PaneView? ViewOf(object? tabStrip) =>
        _paneViews.Values.FirstOrDefault(view => ReferenceEquals(view.Tabs, tabStrip));

    // ── 활성 영역과 포커스 ──

    private void ActivatePane(int paneId)
    {
        if (!_panes.ActivatePane(paneId)) return;
        _restore?.UserChose();
        ShowActivatedPane();
    }

    /// <summary>
    /// Points the shared tools at the active pane's tab. Each visible session keeps its own
    /// tool, unlike a tab change inside one pane, where the open tool follows the tab.
    /// </summary>
    private void ShowActivatedPane()
    {
        var workspace = WorkspaceOf(SelectedTab);
        _navigation.FocusSession(workspace?.ViewModel);
        if (workspace is not null && _shellState.IsDetailsPaneOpen)
        {
            // The side panel and the session's own tool share one file browser.
            if (_shellState.Mode == AppShellMode.Session) HideDetailsPane();
            else if (workspace.CurrentSection != SessionWorkspaceSection.Terminal)
                workspace.NavigateTo(SessionWorkspaceSection.Terminal);
        }
        UpdateSessionArea();
        QueueWorkspaceSnapshot();
        QueueRightPanelState();
        if (SelectedTab is null) FocusActivePane();
    }

    private void Pane_GotFocus(object sender, RoutedEventArgs e)
    {
        // The strip activates a pane when a tab is chosen, not when a press begins a drag.
        if (_holdingPaneFocus || _tabDrag.IsActive || sender is not PaneView view ||
            view.PaneId == _panes.ActivePane || IsInside(e.OriginalSource, view.Tabs))
            return;
        ActivatePane(view.PaneId);
    }

    private static bool IsInside(object? source, DependencyObject ancestor)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor)) return true;
        }
        return false;
    }

    /// <summary>
    /// Taking a session out of the window drops the focus, and XAML may hand it to another
    /// pane. That is not the user choosing the pane.
    /// </summary>
    private void HoldPaneFocus()
    {
        var version = ++_paneFocusVersion;
        _holdingPaneFocus = true;
        if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (version != _paneFocusVersion) return;
            _holdingPaneFocus = false;
            if (_windowClosing || Root.XamlRoot is null) return;
            // The keyboard must never stay with a session other than the one marked active.
            var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
            if (IsInside(focused, PaneArea) && !IsInside(focused, ActivePaneView)) FocusActivePane();
        }))
            _holdingPaneFocus = false;
    }

    private void FocusActivePane()
    {
        if (_windowClosing) return;
        if (SelectedTab?.DataContext is LocalTerminalView local) local.FocusTerminal();
        else if (SelectedTab?.DataContext is SessionView session) session.FocusTerminal();
        // A session that is not connected takes no focus. The keyboard must still leave the
        // terminal of the other pane.
        if (Root.XamlRoot is { } root && !IsInside(FocusManager.GetFocusedElement(root), ActivePaneView))
            ActivePaneView.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Minimizing takes the focus out of the web view and leaves it on the scroll viewer around
    /// the window content, so a restored window would ignore every key until a click (#184).
    /// A text box, button, menu or dialog that kept the focus is left alone.
    /// </summary>
    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            ActiveTerminal()?.CancelHandoff();
            return;
        }
        if (_windowClosing ||
            !_shellState.IsSessionContentVisible || Root.XamlRoot is not { } root ||
            VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count > 0) return;
        if (FocusManager.GetFocusedElement(root) is not DependencyObject focused || IsInside(Root, focused) ||
            ReferenceEquals(focused, ActiveTerminal()))
            FocusActivePane();
    }

    // Leaves the focus alone when it is already in the active pane, for example in Files.
    private void QueueActivePaneFocus(bool force = false)
    {
        var revision = _navigation.Revision;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_windowClosing || revision != _navigation.Revision || Root.XamlRoot is null ||
                !_shellState.IsSessionContentVisible) return;
            var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
            if (force || !IsInside(focused, ActivePaneView) || IsInside(focused, ActivePaneView.Tabs))
                FocusActivePane();
        });
    }

    // The user pointed at this terminal, so its pane is the active one from here on.
    private void Terminal_PasteRequested(object? sender, EventArgs e)
    {
        if (OpenTabs.FirstOrDefault(tab => ReferenceEquals(TerminalOf(tab), sender)) is { } tab &&
            _panes.PaneOf(tab) is { } pane && ReferenceEquals(_panes.SelectedIn(pane), tab) &&
            pane != _panes.ActivePane)
        {
            ActivatePane(pane);
            QueueActivePaneFocus();
        }
    }

    /// <summary>True while the keyboard is in the panes, or nowhere, rather than in a tool beside them.</summary>
    private bool PanesHaveKeyboard() => Root.XamlRoot is { } root &&
        (FocusManager.GetFocusedElement(root) is not { } focused || IsInside(focused, PaneArea));

    private void Pane_EmptyPaneTapped(object? sender, EventArgs e)
    {
        if (sender is not PaneView view) return;
        ActivatePane(view.PaneId);
        FocusActivePane();
    }

    // ── 분할과 합치기 ──

    private void SplitActivePane(PaneSplitDirection direction)
    {
        if (!_shellState.IsSessionContentVisible) return; // Settings or Multi Command covers the panes.
        var check = _panes.SplitActive(direction, PaneArea.ActualWidth, PaneArea.ActualHeight);
        if (check != PaneSplitCheck.Allowed)
        {
            ShowPaneNotice(DescribeSplit(check));
            return;
        }
        UpdateSessionArea();
        QueueActivePaneFocus();
    }

    private void MergeNewestPane()
    {
        if (!_shellState.IsSessionContentVisible || _tabDrag.IsActive || !_panes.MergeNewest()) return;
        ShowActivatedPane();
        QueueActivePaneFocus();
    }

    private static string DescribeSplit(PaneSplitCheck check) => check switch
    {
        PaneSplitCheck.TooManyColumns => Loc.T($"좌우 최대 {PaneWorkspace<TabViewItem>.MaxColumns}열입니다.",
            $"Limit of {PaneWorkspace<TabViewItem>.MaxColumns} columns reached."),
        PaneSplitCheck.TooManyRows => Loc.T($"상하 최대 {PaneWorkspace<TabViewItem>.MaxRows}행입니다.",
            $"Limit of {PaneWorkspace<TabViewItem>.MaxRows} rows reached."),
        PaneSplitCheck.TooManyPanes => Loc.T($"최대 {PaneWorkspace<TabViewItem>.MaxPanes}개 영역입니다.",
            $"Limit of {PaneWorkspace<TabViewItem>.MaxPanes} panes reached."),
        _ => Loc.T("분할할 공간이 부족합니다.", "Not enough space to split."),
    };

    private void ShowPaneNotice(string text)
    {
        PaneNoticeText.Text = text;
        PaneNotice.Visibility = Visibility.Visible;
        _paneNoticeTimer?.Stop();
        _paneNoticeTimer?.Start();
    }

    private void Pane_RemoveRequested(object? sender, EventArgs e)
    {
        if (sender is not PaneView view || !_panes.RemoveEmptyPane(view.PaneId)) return;
        ShowActivatedPane();
        QueueActivePaneFocus();
    }

    private void Pane_SplitMenuRequested(object? sender, EventArgs e)
    {
        if (sender is not PaneView view) return;
        ActivatePane(view.PaneId);
        SplitMenu.ShowAt(view.SplitButton);
    }

    private void SplitMenu_Opening(object sender, object e)
    {
        var visible = _shellState.IsSessionContentVisible;
        var korean = SettingsService.Current.Language != "en";
        var reasons = new List<string>();
        void Prepare(MenuFlyoutItem item, PaneSplitDirection direction, string name)
        {
            var check = _panes.CheckSplit(direction, PaneArea.ActualWidth, PaneArea.ActualHeight);
            item.Text = name;
            item.IsEnabled = visible && check == PaneSplitCheck.Allowed;
            if (check != PaneSplitCheck.Allowed) reasons.Add(DescribeSplit(check));
        }
        Prepare(SplitRightItem, PaneSplitDirection.Right, Loc.T("오른쪽으로 분할", "Split right"));
        Prepare(SplitDownItem, PaneSplitDirection.Down, Loc.T("아래로 분할", "Split down"));
        MergePaneItem.Text = Loc.T("마지막 분할 합치기", "Join the newest split");
        MergePaneItem.IsEnabled = visible && _panes.PaneCount > 1;
        SplitRightItem.KeyboardAcceleratorTextOverride =
            PaneShortcut.Display(SettingsService.Current.SplitPaneShortcut, korean);
        SplitDownItem.KeyboardAcceleratorTextOverride =
            PaneShortcut.Display(SettingsService.Current.SplitPaneDownShortcut, korean);
        MergePaneItem.KeyboardAcceleratorTextOverride =
            PaneShortcut.Display(SettingsService.Current.MergePaneShortcut, korean);
        // A disabled item cannot show a tooltip, so the reason is a line of its own.
        SplitReasonItem.Text = string.Join(" ", reasons.Distinct());
        SplitReasonItem.Visibility = reasons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SplitRight_Click(object sender, RoutedEventArgs e) => SplitActivePane(PaneSplitDirection.Right);
    private void SplitDown_Click(object sender, RoutedEventArgs e) => SplitActivePane(PaneSplitDirection.Down);
    private void MergePane_Click(object sender, RoutedEventArgs e) => MergeNewestPane();

    private void FocusNeighbor(PaneFocusDirection direction)
    {
        if (!_shellState.IsSessionContentVisible || _tabDrag.IsActive ||
            _panes.Neighbor(direction, PaneArea.ActualWidth, PaneArea.ActualHeight) is not int id) return;
        ActivatePane(id);
        QueueActivePaneFocus(force: true);
    }

    /// <summary>Handles pane shortcuts outside a terminal. Text fields keep every key.</summary>
    private bool TryHandlePaneShortcut(KeyRoutedEventArgs e, bool controlDown, bool altDown)
    {
        if (IsKeyDown(Windows.System.VirtualKey.LeftWindows) || IsKeyDown(Windows.System.VirtualKey.RightWindows) ||
            FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox or PasswordBox or RichEditBox)
            return false;
        if (controlDown && altDown && !IsKeyDown(Windows.System.VirtualKey.Shift) &&
            _panes.PaneCount > 1 && PanesHaveKeyboard() &&
            _shellState.IsSessionContentVisible)
        {
            PaneFocusDirection? direction = e.Key switch
            {
                Windows.System.VirtualKey.Left => PaneFocusDirection.Left,
                Windows.System.VirtualKey.Right => PaneFocusDirection.Right,
                Windows.System.VirtualKey.Up => PaneFocusDirection.Up,
                Windows.System.VirtualKey.Down => PaneFocusDirection.Down,
                _ => null,
            };
            if (direction is { } move)
            {
                if (!e.KeyStatus.WasKeyDown) FocusNeighbor(move);
                return true;
            }
        }
        if (PaneShortcut.FromKeyPress((int)e.Key, controlDown, altDown,
                IsKeyDown(Windows.System.VirtualKey.Shift)) is not { } pressed)
            return false;
        var text = pressed.ToString();
        var settings = SettingsService.Current;
        var right = text == settings.SplitPaneShortcut;
        var down = text == settings.SplitPaneDownShortcut;
        if (!right && !down && text != settings.MergePaneShortcut)
            return false;
        // A held key acts once.
        if (e.KeyStatus.WasKeyDown) return true;
        if (right || down) SplitActivePane(down ? PaneSplitDirection.Down : PaneSplitDirection.Right);
        else MergeNewestPane();
        return true;
    }

    // ── 탭 선택과 드래그 ──

    private void Pane_AddTabButtonClick(TabView sender, object args)
    {
        if (ViewOf(sender) is { } view) ActivatePane(view.PaneId);
        ShowNewTabMenu();
    }

    private async void Pane_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) =>
        await CloseShellTabAsync(args.Tab, automatic: false);

    private void Pane_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selection can briefly be null, or another tab, while a tab is moved or removed.
        if (_suppressTabActivation || _tabDrag.IsActive || ViewOf(sender) is not { } view ||
            view.Tabs.SelectedItem is not TabViewItem tab || _panes.PaneOf(tab) != view.PaneId ||
            ReferenceEquals(_panes.SelectedIn(view.PaneId), tab))
            return;
        // The press that starts a drag also selects the tab. A cancelled drag undoes that.
        if (IsKeyDown(Windows.System.VirtualKey.LeftButton))
            _tabDrag.RememberPress(_panes.ActivePane, view.PaneId, _panes.SelectedIn(view.PaneId));
        else
            _tabDrag.ForgetPress();
        ShowChosenTab(tab);
    }

    private void SessionTab_Tapped(object sender, TappedRoutedEventArgs e)
    {
        _tabDrag.ForgetPress();
        if (sender is not TabViewItem tab || IsTapFromButton(e.OriginalSource, tab)) return;
        ShowChosenTab(tab);
    }

    private void ShowChosenTab(TabViewItem tab)
    {
        var previousPane = _panes.ActivePane;
        if (!_panes.Select(tab)) return;
        _restore?.UserChose();
        if (_panes.ActivePane == previousPane)
        {
            SwitchSelectedSession();
            UpdateSessionArea();
            QueueWorkspaceSnapshot();
        }
        else
        {
            ShowActivatedPane();
            QueueActivePaneFocus();
        }
    }

    /// <summary>
    /// TabView finds the dragged tab by its content. The panes show the sessions themselves, so
    /// without a content of its own every tab looks alike and the first one is reported.
    /// </summary>
    private static UIElement NewTabDragIdentity() => new Border();

    private void Pane_TabDragStarting(TabView sender, TabViewTabDragStartingEventArgs args)
    {
        if (_windowClosing || !_tabDrag.Begin(args.Tab, out var operation))
        {
            args.Cancel = true;
            return;
        }

        ActiveTerminal()?.SetInputTarget(false);
        // TabDragCompleted has no DataPackage. Bind the handler to this start and
        // allow only one outstanding native drag, even after Escape.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(10);
        timer.Tick += Tick;
        sender.TabDragCompleted += Completed;
        _endTabDrag = End;
        timer.Start();
        _ = GetAsyncKeyState(VirtualKeyEscape); // Forget an Escape from before the drag.
        // No text or file format: a terminal or file list cannot take a tab as its own drop.
        args.Data.Properties[TabDragKey] = operation.ToString("N");
        args.Data.RequestedOperation = DataPackageOperation.Move;

        void Tick(DispatcherQueueTimer clock, object _) => DragTimer_Tick(clock, operation);

        void Completed(TabView strip, TabViewTabDragCompletedEventArgs result)
        {
            if (!_tabDrag.IsCurrent(operation) || ViewOf(strip) is not { } source ||
                !_tabDrag.Complete(operation, result.Tab, source.PaneId, strip.TabItems.OfType<TabViewItem>().ToArray()))
                return;
            End();
            if (_windowClosing) return;
            ShowActivatedPane();
            QueueActivePaneFocus();
        }

        void End()
        {
            if (_endTabDrag != End) return;
            _endTabDrag = null;
            _tabDrag.Cancel(operation);
            ActiveTerminal()?.SetInputTarget(true);
            timer.Stop();
            timer.Tick -= Tick;
            sender.TabDragCompleted -= Completed;
            ClearDropFeedback();
        }
    }

    // A terminal is a web view in another process and keeps the keyboard during a drag, so
    // neither XAML nor its drag operation sees Escape. Ask Windows for the key instead. A strip
    // is also told only when a drag enters it, so the mark follows the pointer from here.
    private void DragTimer_Tick(DispatcherQueueTimer sender, Guid operation)
    {
        if (!_tabDrag.IsCurrent(operation) || _windowClosing)
        {
            sender.Stop();
            return;
        }
        if (GetAsyncKeyState(VirtualKeyEscape) == 0)
        {
            MoveInsertionMark();
            return;
        }
        sender.Stop();
        _tabDrag.Refuse(operation);
        ClearDropFeedback();
    }

    private void MoveInsertionMark()
    {
        if (_paneViews.Values.FirstOrDefault(view => view.IsShowingInsertion) is not { } view ||
            Root.XamlRoot is not { } root || !GetCursorPos(out var cursor) ||
            !ScreenToClient(WinRT.Interop.WindowNative.GetWindowHandle(this), ref cursor))
            return;
        var pointer = Root.TransformToVisual(view).TransformPoint(new Windows.Foundation.Point(
            cursor.X / root.RasterizationScale, cursor.Y / root.RasterizationScale));
        // A drag by touch or pen leaves the mouse cursor somewhere else.
        var top = view.Tabs.Margin.Top;
        if (pointer.X >= 0 && pointer.X <= view.ActualWidth && pointer.Y >= top && pointer.Y <= top + view.Tabs.ActualHeight)
            view.ShowInsertion(pointer.X);
    }

    private const int VirtualKeyEscape = 0x1B;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Windows.Graphics.PointInt32 point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(IntPtr window, ref Windows.Graphics.PointInt32 point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    private bool IsForeignTabDrag(DragEventArgs e, PaneView target, out Guid operation)
    {
        operation = default;
        return e.DataView.Properties.TryGetValue(TabDragKey, out var token) &&
            Guid.TryParseExact(token as string, "N", out operation) && _tabDrag.CanDropOn(operation, target.PaneId);
    }

    // Inside one strip TabView shows the gap and reorders the tabs itself.
    private void Pane_TabStripDragOver(object sender, DragEventArgs e)
    {
        if (ViewOf(sender) is not { } view || !IsForeignTabDrag(e, view, out _)) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        view.ShowInsertion(e.GetPosition(view).X);
    }

    // The source strip is still inside its drag here, and moving its last tab removes the
    // strip. The move itself waits for the source's TabDragCompleted.
    private void Pane_TabStripDrop(object sender, DragEventArgs e)
    {
        if (ViewOf(sender) is not { } view || !IsForeignTabDrag(e, view, out var operation)) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        _tabDrag.ReserveDrop(operation, view.PaneId, view.ShowInsertion(e.GetPosition(view).X));
        view.ClearDropFeedback();
    }

    private void Pane_EmptyPaneDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not PaneView view || !IsForeignTabDrag(e, view, out _)) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        view.ShowEmptyDropTarget(true);
        e.Handled = true;
    }

    private void Pane_EmptyPaneDrop(object? sender, DragEventArgs e)
    {
        if (sender is not PaneView view || !IsForeignTabDrag(e, view, out var operation)) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        _tabDrag.ReserveDrop(operation, view.PaneId, 0);
        view.ClearDropFeedback();
        e.Handled = true;
    }

    private void ClearDropFeedback()
    {
        foreach (var view in _paneViews.Values) view.ClearDropFeedback();
    }
}
