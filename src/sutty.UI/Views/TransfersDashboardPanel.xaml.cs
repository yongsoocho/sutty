using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.UI.Helpers;
using System;
using System.Runtime.CompilerServices;
using Windows.ApplicationModel.DataTransfer;

namespace sutty.UI.Views;

/// <summary>Shows only the selected shell's browser above the durable transfer queue.</summary>
public sealed partial class TransfersDashboardPanel : UserControl
{
    private readonly ConditionalWeakTable<LocalTerminalView, LocalBrowserPanel> _localBrowsers = new();
    private LocalBrowserPanel? _standaloneBrowser;
    private SessionWorkspaceView? _activeWorkspace;
    private LocalTerminalView? _activeLocal;
    private bool _mounted;
    private int _selectionVersion;

    public event EventHandler? ConnectSshRequested;

    public TransfersDashboardPanel()
    {
        InitializeComponent();
        TransferQueue.SetCompactPresentation(true);
        TransferQueue.SummaryChanged += (_, _) => UpdateQueue();
        UpdateQueue();
    }

    private double _closeButtonSpace;

    /// <summary>Room at the top right for the side panel's close button, or 0 when it has its own row.</summary>
    public double CloseButtonSpace
    {
        get => _closeButtonSpace;
        set
        {
            _closeButtonSpace = value;
            BrowserError.Margin = new Thickness(12, 8, Math.Max(12, value), 8);
            if (BrowserHost.Content is LocalBrowserPanel local) local.HeaderEndSpace = Math.Max(0, value - 12);
            if (_activeWorkspace is { } workspace && ReferenceEquals(BrowserHost.Content, workspace.FileTree))
                workspace.FileTree.HeaderEndSpace = value;
        }
    }

    /// <summary>Names a local or Telnet tab. Empty for SSH, whose file browser names its server.</summary>
    public string LocalIdentity { get; private set; } = "";

    public bool ShowsSsh => _activeWorkspace is not null;

    /// <summary>No alternate session is selected when the current shell has no SSH workspace.</summary>
    public void SetActiveShell(SessionWorkspaceView? workspace, LocalTerminalView? local)
    {
        if (workspace is not null) local = null;
        if (ReferenceEquals(workspace, _activeWorkspace) && ReferenceEquals(local, _activeLocal))
        {
            UpdateIdentity();
            if (_mounted && BrowserHost.Content is null) AttachBrowser();
            return;
        }
        DetachBrowser();
        _activeWorkspace = workspace;
        _activeLocal = local;
        UpdateIdentity();
        if (_mounted) AttachBrowser();
    }

    /// <summary>Releases a closed tab's cached filesystem browser and outstanding enumeration.</summary>
    public void ReleaseLocalShell(LocalTerminalView local)
    {
        if (ReferenceEquals(_activeLocal, local)) SetActiveShell(null, null);
        if (_localBrowsers.TryGetValue(local, out var browser))
        {
            _localBrowsers.Remove(local);
            browser.Dispose();
        }
    }

    public void RefreshFromStore() => TransferQueue.RefreshFromStore();

    public void RefreshLanguage()
    {
        Bindings.Update();
        TransferQueue.RefreshLanguage();
        UpdateQueue();
        if (BrowserHost.Content is LocalBrowserPanel localBrowser) localBrowser.RefreshLanguage();
        UpdateIdentity();
    }

    private int _activeTransfers;
    private bool _hasQueueNotice;

    private void QueueToggle_Click(object sender, RoutedEventArgs e)
    {
        ShowQueue(TransferQueue.Visibility != Visibility.Visible);
        // In a short panel the queue opens below what is on screen.
        if (TransferQueue.Visibility != Visibility.Visible) return;
        UpdateLayout();
        TransferQueue.StartBringIntoView();
    }

    private void UpdateQueue()
    {
        var (active, waiting, failed) = TransferQueue.Summary;
        var parts = new System.Collections.Generic.List<string>();
        if (active > 0) parts.Add(Loc.T($"진행 중 {active:N0}", $"{active:N0} active"));
        if (waiting > 0) parts.Add(Loc.T($"이어받기 대기 {waiting:N0}", $"{waiting:N0} to resume"));
        if (failed > 0) parts.Add(Loc.T($"실패 {failed:N0}", $"{failed:N0} failed"));
        QueueSummaryText.Text = parts.Count > 0 ? string.Join(" · ", parts) : Loc.T("진행 중인 전송 없음", "No active transfers");
        // Only a new transfer or notice opens it, so that a queue the user has closed stays closed.
        var opens = active > _activeTransfers || TransferQueue.HasNotice && !_hasQueueNotice;
        (_activeTransfers, _hasQueueNotice) = (active, TransferQueue.HasNotice);
        ShowQueue(opens || TransferQueue.Visibility == Visibility.Visible);
    }

    private void ShowQueue(bool shown)
    {
        TransferQueue.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        UpdateRows();
        QueueChevron.Glyph = shown ? "\uE70D" : "\uE70E";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(QueueToggle, $"{Loc.T("전송 큐", "Transfer queue")}, {QueueSummaryText.Text}, " +
            (shown ? Loc.T("접기", "collapse") : Loc.T("펼치기", "expand")));
    }

    private void PageScroll_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRows();

    /// <summary>
    /// The rows share the height of a tall panel. A short one gives the lists the height they need
    /// and scrolls, so that every file and both transfer buttons stay within reach.
    /// </summary>
    private void UpdateRows()
    {
        var shown = TransferQueue.Visibility == Visibility.Visible;
        if (BrowserHost.Content is FileTreePanel files)
            files.SetExpandedQueueHeader(shown ? QueueHeader : null);

        var (width, height) = (PageScroll.ActualWidth, PageScroll.ActualHeight);
        if (width <= 0 || height <= 0) return;
        var isShort = height < 480;
        // The lists are side by side from 900, and a local shell has only one.
        var single = width >= 916 || BrowserHost.Content is LocalBrowserPanel;
        Page.Height = isShort ? double.NaN : height;
        BrowserRow.Height = isShort ? new GridLength(single ? 360 : 600) : new GridLength(3, GridUnitType.Star);
        QueueRow.Height = !shown ? GridLength.Auto
            : isShort ? new GridLength(260) : new GridLength(2, GridUnitType.Star);
    }

    private void UpdateIdentity()
    {
        // A Telnet tab's title and identity are the same address. It browses this
        // PC only, so the header says that and nothing else.
        LocalIdentity = _activeWorkspace is not null ? ""
            : _activeLocal is { IsTelnet: false } local
                ? $"{local.ConnectionKindText} · {local.DisplayTitle} · {local.ConnectionIdentity}"
                : Loc.T("이 PC · 로컬 파일", "This PC · local files");
        if (BrowserHost.Content is not LocalBrowserPanel browser) return;
        // A Telnet tab browses this PC only. It never offers a remote connection and
        // never borrows another tab's SSH session for a transfer.
        var isTelnet = _activeLocal?.IsTelnet == true;
        browser.SetShell(LocalIdentity, LocalIdentity + "\n" + (isTelnet
            ? Loc.T("이 PC의 로컬 파일입니다. Telnet 탭에서는 파일을 전송하지 않습니다.",
                "Local files on this PC. A Telnet tab does not transfer files.")
            : Loc.T("이 PC의 로컬 파일입니다. 아래 전송 큐는 모든 탭의 작업을 표시합니다.",
                "Local files on this PC. The queue below includes all tabs.")), canConnectSsh: !isTelnet);
    }

    // The queue accepts a drag only from the selected SSH tab's own file lists.
    private void Queue_DragOver(object sender, DragEventArgs e)
    {
        if (_activeWorkspace?.FileTree is not { } files ||
            !files.TryDescribeQueueDrop(e.DataView, out var caption)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = caption;
        e.Handled = true;
    }

    private async void Queue_Drop(object sender, DragEventArgs e)
    {
        if (_activeWorkspace?.FileTree is not { } files) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            await files.AcceptQueueDropAsync(e.DataView);
            TransferQueue.RefreshFromStore();
        }
        finally { deferral.Complete(); }
    }

    private void Dashboard_Loaded(object sender, RoutedEventArgs e)
    {
        _mounted = true;
        AttachBrowser();
        TransferQueue.RefreshFromStore();
    }

    private void Dashboard_Unloaded(object sender, RoutedEventArgs e)
    {
        // Switching tabs takes this page out and puts it back at once. WinUI can report the
        // removal after that, when the page is on screen again.
        if (IsLoaded) return;
        _mounted = false;
        DetachBrowser();
    }

    private void DetachBrowser()
    {
        ++_selectionVersion;
        if (_activeLocal is not null) _activeLocal.WorkingDirectoryChanged -= Local_WorkingDirectoryChanged;
        if (BrowserHost.Content is LocalBrowserPanel localBrowser) localBrowser.CancelPendingNavigation();
        _activeWorkspace?.RestoreFileBrowser(BrowserHost);
        BrowserHost.Content = null;
        BrowserError.Visibility = Visibility.Collapsed;
    }

    private async void AttachBrowser()
    {
        var version = ++_selectionVersion;
        UpdateIdentity();
        BrowserError.Visibility = Visibility.Collapsed;
        try
        {
            if (_activeWorkspace is { } workspace)
            {
                var shown = workspace.ShowFileBrowserAsync(BrowserHost);
                UpdateRows();
                CloseButtonSpace = _closeButtonSpace;
                await shown;
            }
            else if (_activeLocal is { } local)
            {
                var browser = _localBrowsers.GetValue(local, _ => CreateLocalBrowser());
                ShowLocalBrowser(browser);
                if (local.IsExternalCommand)
                    await browser.ShowLocalPcAsync();
                else
                {
                    local.WorkingDirectoryChanged -= Local_WorkingDirectoryChanged;
                    local.WorkingDirectoryChanged += Local_WorkingDirectoryChanged;
                    if (string.IsNullOrWhiteSpace(local.WorkingDirectory))
                        await browser.ShowLocalPcAsync();
                    else
                        await browser.FollowWorkingDirectoryAsync(local.WorkingDirectory, force: true);
                }
            }
            else
            {
                var browser = _standaloneBrowser ??= CreateLocalBrowser();
                ShowLocalBrowser(browser);
                await browser.ShowLocalPcAsync();
            }
        }
        catch (Exception error)
        {
            if (!_mounted || version != _selectionVersion) return;
            BrowserError.Text = Loc.T($"파일을 열 수 없습니다. {error.Message}",
                $"Could not open the file browser. {error.Message}");
            BrowserError.Visibility = Visibility.Visible;
        }
    }

    private LocalBrowserPanel CreateLocalBrowser()
    {
        var browser = new LocalBrowserPanel();
        browser.ConnectSshRequested += (_, _) => ConnectSshRequested?.Invoke(this, EventArgs.Empty);
        return browser;
    }

    private void ShowLocalBrowser(LocalBrowserPanel browser)
    {
        browser.RefreshLanguage();
        BrowserHost.Content = browser;
        UpdateRows();
        UpdateIdentity();
        CloseButtonSpace = _closeButtonSpace;
    }

    private async void Local_WorkingDirectoryChanged(object? sender, string directory)
    {
        if (!_mounted || !ReferenceEquals(sender, _activeLocal) ||
            BrowserHost.Content is not LocalBrowserPanel browser) return;
        // The per-tab browser owns cancellation/versioning; a late A result cannot publish in B.
        if (string.IsNullOrWhiteSpace(directory)) await browser.ShowLocalPcAsync();
        else await browser.FollowWorkingDirectoryAsync(directory);
    }
}
