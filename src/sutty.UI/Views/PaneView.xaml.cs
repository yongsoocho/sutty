using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Setting;
using sutty.UI.Helpers;
using System;

namespace sutty.UI.Views;

/// <summary>
/// One split pane: its own tab strip and the selected tab's session. The window owns the
/// sessions and decides what each pane shows.
/// </summary>
public sealed partial class PaneView : UserControl
{
    public int PaneId { get; }

    internal TabView Tabs => TabStrip;
    internal FrameworkElement SplitButton => SplitMenuButton;
    internal FrameworkElement NewTabMenuAnchor =>
        AddTabButton is { IsLoaded: true, Visibility: Visibility.Visible } add ? add : TabStrip;

    internal event EventHandler? SplitMenuRequested;
    internal event EventHandler? RemoveRequested;
    internal event EventHandler? EmptyPaneTapped;
    internal event EventHandler<DragEventArgs>? EmptyPaneDragOver;
    internal event EventHandler<DragEventArgs>? EmptyPaneDrop;

    public PaneView(int paneId)
    {
        PaneId = paneId;
        InitializeComponent();
        TabStrip.SizeChanged += (_, args) =>
        {
            FitTabHeaders();
            // A strip that got narrower keeps its scroll position, which can leave the selected tab outside.
            if (args.NewSize.Width < args.PreviousSize.Width)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowSelectedTab);
        };
        RefreshLanguage();
    }

    /// <summary>The mounted session. Clear it before showing the same session in another pane.</summary>
    internal object? SessionContent
    {
        get => SessionHost.Content;
        set => SessionHost.Content = value;
    }

    internal void ShowState(bool sessionsVisible, bool active, bool onlyPane, bool empty, bool starting)
    {
        SessionHost.Visibility = sessionsVisible ? Visibility.Visible : Visibility.Collapsed;
        EmptyTabHeader.Visibility = onlyPane && empty && starting ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = sessionsVisible && empty && !onlyPane ? Visibility.Visible : Visibility.Collapsed;
        ActiveOutline.Visibility = sessionsVisible && active && !onlyPane ? Visibility.Visible : Visibility.Collapsed;
        // Without a connected terminal the pane itself takes the keyboard, so that typing
        // never stays with the session of another pane.
        IsTabStop = !onlyPane;
        FitTabHeaders();
    }

    private void ShowSelectedTab()
    {
        if (TabStrip.SelectedItem is TabViewItem { IsLoaded: true } tab)
            tab.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    // SizeToContent otherwise lets a long header push its own close button out
    // of the viewport. Reserve both scroll arrows, add and split, even on overflow.
    private void FitTabHeaders()
    {
        if (TabStrip.ActualWidth <= 0) return;
        var compact = TabStrip.ActualWidth < 400;
        var arrows = TabStrip.TabItems.Count > 1 ? 48 : 0;
        var width = Math.Max(88, TabStrip.ActualWidth - 86 - arrows);
        foreach (TabViewItem tab in TabStrip.TabItems)
        {
            if (tab.Header is not StackPanel header || header.Children.Count < 2 ||
                header.Children[1] is not TextBlock title) continue;
            tab.MaxWidth = compact ? width : double.PositiveInfinity;
            title.MaxWidth = compact ? Math.Max(24, width - 68) : 240;
            if (header.Children.Count > 2 && tab.DataContext is LocalTerminalView { IsTelnet: false })
                header.Children[2].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    internal void RefreshLanguage()
    {
        Bindings.Update();
        AutomationProperties.SetName(this, Loc.T("분할 영역", "Split pane"));
    }

    // WinUI keeps the add button and its style inside the TabView template.
    private Button? AddTabButton =>
        VisualTreeHelper.GetChildrenCount(TabStrip) > 0 &&
        VisualTreeHelper.GetChild(TabStrip, 0) is FrameworkElement root
            ? root.FindName("AddButton") as Button : null;

    private void SplitMenuButton_Loaded(object sender, RoutedEventArgs args)
    {
        if (AddTabButton is { } add)
            SplitMenuButton.Style = add.Style;
    }

    private void SplitToolTip_Opened(object sender, RoutedEventArgs e)
    {
        var settings = SettingsService.Current;
        string Label(string action, string key) => key.Length == 0
            ? action
            : $"{action} ({PaneShortcut.Display(key, settings.Language != "en")})";

        ((ToolTip)sender).Content = string.Join(Environment.NewLine,
            Loc.T("화면 분할 (최대 4열 × 2행)", "Split panes (up to 4 columns × 2 rows)"),
            Label(Loc.T("오른쪽으로 분할", "Split right"), settings.SplitPaneShortcut),
            Label(Loc.T("아래로 분할", "Split down"), settings.SplitPaneDownShortcut),
            Label(Loc.T("마지막 분할 합치기", "Join the newest split"), settings.MergePaneShortcut));
    }

    internal bool IsShowingInsertion => InsertionMark.Visibility == Visibility.Visible;

    /// <summary>
    /// Shows where a tab dropped at <paramref name="pointer"/>, in this pane's coordinates,
    /// would go and returns that position.
    /// </summary>
    internal int ShowInsertion(double pointer)
    {
        var index = 0;
        var x = TabStrip.Margin.Left;
        for (; index < TabStrip.TabItems.Count; index++)
        {
            if (TabStrip.TabItems[index] is not TabViewItem { IsLoaded: true } tab) continue;
            var left = tab.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            x = left;
            if (pointer < left + tab.ActualWidth / 2) break;
            x = left + tab.ActualWidth;
        }
        InsertionMark.Margin = new Thickness(Math.Clamp(x - 1, 0, Math.Max(0, ActualWidth - 2)), 0, 0, 4);
        InsertionMark.Visibility = Visibility.Visible;
        return index;
    }

    internal void ShowEmptyDropTarget(bool show) =>
        EmptyState.Opacity = show ? 0.6 : 1;

    internal void ClearDropFeedback()
    {
        InsertionMark.Visibility = Visibility.Collapsed;
        ShowEmptyDropTarget(false);
    }

    private void TabStrip_DragLeave(object sender, DragEventArgs e) => ClearDropFeedback();
    private void EmptyState_DragLeave(object sender, DragEventArgs e) => ClearDropFeedback();
    private void EmptyState_DragOver(object sender, DragEventArgs e) => EmptyPaneDragOver?.Invoke(this, e);
    private void EmptyState_Drop(object sender, DragEventArgs e) => EmptyPaneDrop?.Invoke(this, e);
    private void EmptyState_Tapped(object sender, TappedRoutedEventArgs e) => EmptyPaneTapped?.Invoke(this, EventArgs.Empty);
    private void SplitMenuButton_Click(object sender, RoutedEventArgs e) => SplitMenuRequested?.Invoke(this, EventArgs.Empty);
    private void RemovePane_Click(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(this, EventArgs.Empty);
}
