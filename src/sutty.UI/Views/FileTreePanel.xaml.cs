using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Models;
using sutty.Core.Sessions;
using sutty.Core.Sftp;
using sutty.Setting;
using sutty.UI.Helpers;
using sutty.UI.Services;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using UiSftpTransferDirection = sutty.UI.ViewModels.SftpTransferDirection;

namespace sutty.UI.Views;

/// <summary>Dual-pane local/SFTP browser and compact transfer surface for one SSH session.</summary>
public sealed partial class FileTreePanel : UserControl
{
    public IntPtr OwnerWindowHandle { get; set; }
    public event EventHandler<string>? OpenTerminalHereRequested;

    public ObservableCollection<FileNode> RootNodes { get; } = [];
    public BrowserItemCollection<FileNode> RemoteItems { get; } = [];
    public ObservableCollection<SftpTransferItemVm> Transfers { get; } = [];
    public LocalFileBrowserViewModel LocalBrowser { get; } =
        new(new LocalFileBrowserService());

    private ISftpService? _sftp;
    private ISshSession? _session;
    private CancellationTokenSource _sessionCts = new();
    private CancellationTokenSource? _navigationCts;
    private readonly SemaphoreSlim _transferWorkerGate = new(1, 1);
    private readonly SftpTransferQueueStore _transferQueue = SftpTransferQueueStore.Default;
    private readonly string _targetLeaseOwnerToken = Guid.NewGuid().ToString("N");
    private readonly FileTreeTransferCenterExecutor _transferCenterExecutor;
    private readonly HashSet<string> _liveWorkerJobIds = new(StringComparer.Ordinal);
    private IDisposable? _transferCenterRegistration;
    private IDisposable? _legacyTransferRegistration;
    private string? _registeredTransferTargetId;
    private int _sessionVersion;
    private int _navigationVersion;
    private string _currentPath = "/";
    private bool _isAvailable = true;
    private bool _localInitialized;

    private string _serverName = "";
    private string _remoteTarget = "";
    private double _headerEndSpace;
    private bool _remoteHeaderPinned;
    private Grid? _expandedQueueHeader;

    /// <summary>The saved name of the server. The address alone is shown when there is none.</summary>
    public string ServerName
    {
        get => _serverName;
        set
        {
            _serverName = value;
            RefreshRemoteTargetIdentity();
        }
    }

    /// <summary>Room that the side panel's close button needs at the end of the server line.</summary>
    public double HeaderEndSpace
    {
        get => _headerEndSpace;
        set
        {
            if (_headerEndSpace == value) return;
            _headerEndSpace = value;
            UpdateBrowserLayout(BrowserViewport.ActualWidth, BrowserViewport.ActualHeight);
        }
    }

    // The dashboard queue already lists the transfers. Keep the session's own resume
    // action beside the queue toggle, including when the queue filters hide its jobs.
    internal void SetExpandedQueueHeader(Grid? header)
    {
        if (ReferenceEquals(header, _expandedQueueHeader)) return;
        (_expandedQueueHeader ?? TransfersHeader).Children.Remove(ResumeRestoredButton);
        _expandedQueueHeader = header;
        ResumeRestoredButton.Margin = header is null ? default : new Thickness(0, 0, 12, 0);
        (header ?? TransfersHeader).Children.Add(ResumeRestoredButton);
        UpdateTransferCard();
        UpdateBrowserLayout(BrowserViewport.ActualWidth, BrowserViewport.ActualHeight);
    }

    private void UpdateTransferCard() =>
        TransfersPanel.Visibility = _expandedQueueHeader is null && Transfers.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;

    private void BrowserViewport_SizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateBrowserLayout(e.NewSize.Width, e.NewSize.Height);

    private void UpdateBrowserLayout(double width, double height)
    {
        var wide = width >= 900;
        // With the queue open, let both stacked lists fit above it before resorting to scrolling.
        var stackedMinimum = _expandedQueueHeader is null ? 560 : 400;
        BrowserLayout.Height = Math.Max(wide ? 320 : stackedMinimum, height);
        TransferActionsColumn.Width = wide ? new GridLength(170) : new GridLength(0);
        RemoteBrowserColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        TransferActionsRow.Height = wide ? new GridLength(0) : GridLength.Auto;
        // Stacked, the server comes first and gets the larger share. Side by side, this PC stays on the left.
        FirstBrowserRow.Height = new GridLength(wide ? 1 : 6, GridUnitType.Star);
        RemoteBrowserRow.Height = wide ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
        TransferButtonsColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        TransferTextColumn.Width = wide ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetRow(TransferDestinationText, wide ? 1 : 0);
        Grid.SetColumn(TransferDestinationText, wide ? 0 : 1);
        PlaceRemoteHeader(pinned: !wide);
        Grid.SetRow(LocalBrowserCard, wide ? 0 : 2);
        Grid.SetColumnSpan(LocalBrowserCard, wide ? 1 : 3);
        Grid.SetColumn(BrowserTransferActions, wide ? 1 : 0);
        Grid.SetRow(BrowserTransferActions, wide ? 0 : 1);
        Grid.SetColumnSpan(BrowserTransferActions, wide ? 1 : 3);
        Grid.SetColumn(RemoteBrowserCard, wide ? 2 : 0);
        Grid.SetRow(RemoteBrowserCard, 0);
        Grid.SetColumnSpan(RemoteBrowserCard, wide ? 1 : 3);
    }

    // The line that names the server stays on screen while the lists below it scroll.
    private void PlaceRemoteHeader(bool pinned)
    {
        if (_remoteHeaderPinned != pinned)
        {
            // Parent is not reliable here: it is empty until the panel is on screen.
            var (from, to) = pinned ? (RemoteBrowserGrid, PanelRoot) : (PanelRoot, RemoteBrowserGrid);
            from.Children.Remove(RemoteHeader);
            to.Children.Insert(0, RemoteHeader);
            _remoteHeaderPinned = pinned;
        }
        RemoteHeader.Margin = new Thickness(0, 0, pinned ? _headerEndSpace : 0, 0);
    }

    public FileTreePanel()
    {
        InitializeComponent();
        Transfers.CollectionChanged += (_, _) => UpdateTransferCard();
        UpdateColumnHeaders();
        RefreshRemoteTargetIdentity();
        InitializeRemoteEditing();
        _transferCenterExecutor = new FileTreeTransferCenterExecutor(this);
        Loaded += (_, _) =>
        {
            _isAvailable = true;
            _dialogRoot = XamlRoot;
            _ = EnsureLocalBrowserAsync();
            _ = LoadAsync(_session);
        };
        Unloaded += (_, _) =>
        {
            // MainWindow caches this panel so transfers survive a temporary navigation
            // to Home/History/Commands. Session changes and disconnect events still call
            // InvalidateSessionOperations and cancel work tied to the old server.
            _isAvailable = false;
            FileTree.IsEnabled = false;
            CancelNavigation();
        };
    }

    public void RefreshLanguage()
    {
        Bindings.Update();
        UpdateColumnHeaders();
        RefreshRemoteTargetIdentity();
        RefreshRemoteEditingLanguage();
        foreach (var transfer in Transfers)
            transfer.RefreshLanguage();
        UpdateTransferButtons();
        if (_sftp is not null)
            _ = NavigateToPathAsync(_currentPath); // recreate localized data-template flyouts

        if (_session is not { } session) return;
        if (session.State == SessionState.Failed)
            ShowStatus(Loc.T("SSH 연결에 실패했습니다.", "SSH connection failed."));
        else if (session.State == SessionState.Connected && session.SftpState == SftpConnectionState.Connecting)
            ShowStatus(Loc.T("SFTP에 연결하는 중입니다…", "Connecting to SFTP…"), failed: false);
        else if (session.State == SessionState.Connected &&
                 session.SftpState == SftpConnectionState.Unavailable &&
                 string.IsNullOrWhiteSpace(session.LastSftpError))
            ShowStatus(Loc.T("서버에서 SFTP subsystem을 사용할 수 없습니다.",
                "The SFTP subsystem is unavailable on this server."));
    }

    private void RefreshRemoteTargetIdentity()
    {
        if (_session is not { } session)
        {
            _remoteTarget = Loc.T("원격", "REMOTE");
            RemoteNameRun.Text = _remoteTarget;
            RemoteDetailRun.Text = "";
            ToolTipService.SetToolTip(RemoteTargetText, null);
            return;
        }

        var identity = $"{session.Info.Username}@{session.Info.Host}:{session.Info.Port}";
        // A lost connection looks like a ready one until the next request, so the line says it.
        var lost = session.IsSftpConnectionLost
            ? Loc.T("끊김, 다음 요청 때 재연결", "disconnected, reconnects on next use") : "";
        var target = $"SFTP · {identity}" + (lost.Length > 0 ? $" · {lost}" : "");
        _remoteTarget = target;
        var named = _serverName.Length > 0 && _serverName != session.Info.Host && !identity.StartsWith(_serverName, StringComparison.Ordinal);
        RemoteNameRun.Text = named ? _serverName : identity;
        // The state comes before the address, so that a narrow panel cuts the address.
        var details = string.Join(" · ", new[] { lost, named ? identity : "" }.Where(part => part.Length > 0));
        RemoteDetailRun.Text = details.Length > 0 ? "  " + details : "";
        ToolTipService.SetToolTip(RemoteTargetText, new TextBlock
        {
            MaxWidth = 380,
            TextWrapping = TextWrapping.Wrap,
            Text = target + "\n\n" + Loc.T(
                "터미널 안에서 실행한 ssh는 Files 대상을 바꾸지 않습니다. 다른 서버의 파일은 새 연결에서 목적지 서버를 입력한 뒤, 고급 연결 옵션 → 연결 경로 → SSH Jump에 현재 서버를 경유 서버로 지정하세요.",
                "Running ssh inside the terminal does not change the Files target. For another server's files, enter that destination in a new connection, then choose Advanced connection options → Connection route → SSH Jump and use the current server as the relay."),
        });
    }

    public async Task LoadAsync(ISshSession? session)
    {
        var sameReadySession = ReferenceEquals(_session, session) &&
            session is { State: SessionState.Connected, SftpState: SftpConnectionState.Ready } &&
            ReferenceEquals(_sftp, session.Sftp) && RootNodes.Count > 0;
        if (sameReadySession)
        {
            if (_isAvailable)
                FileTree.IsEnabled = true;
            UpdateTransferButtons();
            RefreshRestoredTransfers();
            return;
        }

        var sessionChanged = !ReferenceEquals(_session, session);
        DetachSession();
        if (sessionChanged)
        {
            InvalidateSessionOperations(clearTransfers: true);
            ClearDirectoryRoot(LocalDirectoryTree);
            _location = session is null ? new BrowserLocation() : _locations.GetValue(session, owner =>
                new BrowserLocation { RemotePath = owner.Info.InitialRemotePath });
            if (!string.IsNullOrEmpty(_location.LocalPath)) _ = NavigateLocalAsync(_location.LocalPath);
            else if (_localInitialized) ApplyLocalBrowserState();
            _remoteHistory.Clear();
            _browserDrag = null;
            RootNodes.Clear();
            RemoteItems.Clear();
            PathBox.Text = "";
            FileTree.IsEnabled = false;
        }
        _session = session;
        RefreshRemoteTargetIdentity();
        ApplyBrowserNavigationState();

        if (session is null)
        {
            _sftp = null;
            RootNodes.Clear();
            RemoteItems.Clear();
            PathBox.Text = "";
            FileTree.IsEnabled = false;
            ShowStatus(null);
            LoadingRing.IsActive = false;
            SftpUnavailableState.Visibility = Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
            ResumeRestoredButton.Visibility = Visibility.Collapsed;
            UpdateTransferButtons();
            return;
        }

        session.StateChanged += OnSessionStateChanged;
        session.SftpStateChanged += OnSftpStateChanged;
        EmptyState.Visibility = Visibility.Collapsed;
        SftpUnavailableState.Visibility = Visibility.Collapsed;

        if (session.State != SessionState.Connected)
        {
            _sftp = null;
            InvalidateSessionOperations(clearTransfers: true);
            RootNodes.Clear();
            RemoteItems.Clear();
            FileTree.IsEnabled = false;
            LoadingRing.IsActive = session.State == SessionState.Connecting;
            ShowStatus(session.State == SessionState.Failed
                ? Loc.T("SSH 연결에 실패했습니다.", "SSH connection failed.")
                : null);
            UpdateTransferButtons();
            return;
        }

        switch (session.SftpState)
        {
            case SftpConnectionState.Ready:
                _sftp = session.Sftp;
                RegisterTransferCenterExecutor();
                if (_isAvailable)
                    await NavigateToPathAsync(_location.RemotePath);
                RefreshRestoredTransfers();
                break;
            case SftpConnectionState.Unavailable:
                _sftp = null;
                InvalidateSessionOperations(clearTransfers: true);
                RootNodes.Clear();
                RemoteItems.Clear();
                FileTree.IsEnabled = false;
                LoadingRing.IsActive = false;
                SftpUnavailableState.Visibility = Visibility.Visible;
                ShowStatus(string.IsNullOrWhiteSpace(session.LastSftpError)
                    ? Loc.T("서버에서 SFTP subsystem을 사용할 수 없습니다.",
                        "The SFTP subsystem is unavailable on this server.")
                    : session.LastSftpError);
                break;
            default:
                _sftp = null;
                RootNodes.Clear();
                RemoteItems.Clear();
                FileTree.IsEnabled = false;
                LoadingRing.IsActive = true;
                ShowStatus(Loc.T("SFTP에 연결하는 중입니다…", "Connecting to SFTP…"), failed: false);
                break;
        }
        UpdateTransferButtons();
    }

    /// <summary>Navigate the active SFTP browser to an absolute remote path.</summary>
    public Task NavigateToPathAsync(string path) => NavigateRemoteCoreAsync(path, 0);

    private async Task NavigateRemoteCoreAsync(string path, int historyOffset)
    {
        var sftp = _sftp;
        if (sftp is null || !_isAvailable) return;

        CancelNavigation();
        var cts = new CancellationTokenSource();
        _navigationCts = cts;
        var sessionVersion = _sessionVersion;
        var navigationVersion = ++_navigationVersion;
        var normalized = RemotePath.Normalize(path);

        LoadingRing.IsActive = true;
        FileTree.IsEnabled = false;
        UpdateTransferButtons();
        ShowStatus(null);
        try
        {
            var entries = await sftp.ListDirectoryAsync(normalized, cts.Token);
            if (!IsCurrent(sftp, sessionVersion, navigationVersion, cts.Token)) return;

            var root = new FileNode(new RemoteFileEntry
            {
                Name = normalized,
                FullPath = normalized,
                IsDirectory = true,
            }) { IsExpanded = true, SessionVersion = sessionVersion };
            PopulateChildren(root, entries, sessionVersion);

            _location.RemotePath = normalized;
            SetDirectoryRoot(RemoteDirectoryTree, "/");
            SelectLoadedDirectory(RemoteDirectoryTree, normalized);
            _currentPath = normalized;
            PathBox.Text = normalized;
            RootNodes.Clear();
            RootNodes.Add(root);
            _remoteHistory.Record(normalized, historyOffset);
            ApplyRemoteBrowserView();
            FileTree.IsEnabled = true;
            ApplyBrowserNavigationState();
            UpdateTransferButtons();
        }
        catch (OperationCanceledException)
        {
            // A newer navigation or active-session change superseded this request.
        }
        catch (Exception ex)
        {
            if (IsCurrent(sftp, sessionVersion, navigationVersion, CancellationToken.None))
                ShowOperationError(Loc.T("폴더를 열 수 없습니다", "Could not open folder"), ex);
        }
        finally
        {
            if (navigationVersion == _navigationVersion)
            {
                LoadingRing.IsActive = false;
                FileTree.IsEnabled = _isAvailable && RootNodes.Count > 0 && _sftp is not null;
                if (RootNodes.Count > 0) PathBox.Text = _currentPath;
                UpdateTransferButtons();
            }
        }
    }

    private void OnSessionStateChanged(object? sender, SessionState state)
    {
        if (sender is not ISshSession session || !ReferenceEquals(session, _session)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(session, _session)) _ = LoadAsync(session);
        });
    }

    private void OnSftpStateChanged(object? sender, SftpConnectionState state)
    {
        // Dedicated SFTP publishes Ready immediately before Connected. Load once
        // from the session event so we don't cancel and repeat the initial listing.
        if (sender is ISshSession { Info.Mode: SessionMode.SftpOnly }) return;
        if (sender is not ISshSession session || !ReferenceEquals(session, _session)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(session, _session)) return;
            RefreshRemoteTargetIdentity();
            _ = LoadAsync(session);
        });
    }

    private void DetachSession()
    {
        DisposeTransferCenterRegistration();
        if (_session is null) return;
        _session.StateChanged -= OnSessionStateChanged;
        _session.SftpStateChanged -= OnSftpStateChanged;
    }

    private void RegisterTransferCenterExecutor()
    {
        if (_session is not
            {
                State: SessionState.Connected,
                SftpState: SftpConnectionState.Ready,
            } || _sftp is null)
        {
            DisposeTransferCenterRegistration();
            return;
        }

        var targetId = CurrentSftpPersistenceId();
        if (_transferCenterRegistration is not null &&
            string.Equals(_registeredTransferTargetId, targetId, StringComparison.Ordinal))
        {
            return;
        }

        DisposeTransferCenterRegistration();
        _transferCenterRegistration = TransferCenterService.Default.RegisterExecutor(
            targetId,
            _transferCenterExecutor);
        _legacyTransferRegistration = TransferCenterService.Default.RegisterExecutor(LegacySftpPersistenceId(), _transferCenterExecutor);
        _registeredTransferTargetId = targetId;
    }

    private void DisposeTransferCenterRegistration()
    {
        _legacyTransferRegistration?.Dispose();
        _legacyTransferRegistration = null;
        _transferCenterRegistration?.Dispose();
        _transferCenterRegistration = null;
        _registeredTransferTargetId = null;
    }

    private void InvalidateSessionOperations(bool clearTransfers)
    {
        ClearDirectoryRoot(RemoteDirectoryTree);
        _sessionVersion++;
        _sessionCts.Cancel();
        _sessionCts.Dispose();
        _sessionCts = new CancellationTokenSource();
        CancelNavigation();
        foreach (var transfer in Transfers.Where(item => item.CanCancel).ToList())
            transfer.Cancel();
        if (clearTransfers)
        {
            foreach (var transfer in Transfers.Where(item => !item.IsActive))
                transfer.Dispose();
            Transfers.Clear();
            ResumeRestoredButton.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelNavigation()
    {
        _navigationCts?.Cancel();
        _navigationCts?.Dispose();
        _navigationCts = null;
    }

    private bool IsCurrent(
        ISftpService sftp, int sessionVersion, int navigationVersion, CancellationToken token) =>
        !token.IsCancellationRequested &&
        _isAvailable &&
        ReferenceEquals(_sftp, sftp) &&
        sessionVersion == _sessionVersion &&
        navigationVersion == _navigationVersion;

    private static void PopulateChildren(
        FileNode parent, IReadOnlyList<RemoteFileEntry> entries, int sessionVersion)
    {
        parent.Children.ReplaceWith(entries.Select(entry => new FileNode(entry)
        {
            Parent = parent,
            SessionVersion = sessionVersion,
            HasUnrealizedChildren = entry.IsDirectory,
        }));
    }

    private async Task LoadChildrenAsync(FileNode directory)
    {
        var sftp = _sftp;
        var cts = _navigationCts;
        if (sftp is null || cts is null || !IsNodeCurrent(directory)) return;
        var sessionVersion = _sessionVersion;
        var navigationVersion = _navigationVersion;
        var entries = await sftp.ListDirectoryAsync(directory.FullPath, cts.Token);
        if (!IsCurrent(sftp, sessionVersion, navigationVersion, cts.Token)) return;
        PopulateChildren(directory, entries, sessionVersion);
    }

    private async void FileTree_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (args.Item is not FileNode node || !node.HasUnrealizedChildren || !IsNodeCurrent(node)) return;
        node.HasUnrealizedChildren = false;
        try
        {
            await LoadChildrenAsync(node);
        }
        catch (OperationCanceledException)
        {
            if (_isAvailable && node.SessionVersion == _sessionVersion && _sftp is not null)
                node.HasUnrealizedChildren = true;
        }
        catch (Exception ex)
        {
            node.HasUnrealizedChildren = true;
            ShowOperationError(Loc.T("폴더를 열 수 없습니다", "Could not open folder"), ex);
        }
    }

    /// <summary>
    /// The row under the pointer: its icon, name or blank area. Never the selected row
    /// and never the list's own DataContext.
    /// </summary>
    private static T? RowItem<T>(ListViewBase list, object? source) where T : class
    {
        for (var element = source as DependencyObject;
             element is not null && !ReferenceEquals(element, list);
             element = VisualTreeHelper.GetParent(element))
        {
            if (element is ListViewItem container)
                return list.ItemFromContainer(container) as T;
        }
        return null;
    }

    private async void Node_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // A second double-click while the folder is still opening must not enter twice.
        if (LoadingRing.IsActive ||
            RowItem<FileNode>(FileTree, e.OriginalSource) is not { IsDirectory: true } node ||
            !IsNodeCurrent(node)) return;
        e.Handled = true;
        await NavigateToPathAsync(node.FullPath);
    }

    private async void ParentPath_Click(object sender, RoutedEventArgs e)
        => await NavigateToPathAsync(RemotePath.GetDirectory(_currentPath));

    private async void GoPath_Click(object sender, RoutedEventArgs e)
        => await NavigateToPathAsync(PathBox.Text);

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshDirectoryRoot(RemoteDirectoryTree);
        await NavigateToPathAsync(_currentPath);
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var sftp = _sftp;
        if (sftp is null || !_isAvailable)
            return;
        var sessionVersion = _sessionVersion;
        var initialNavigationVersion = _navigationVersion;
        var searchDirectory = _currentPath;

        var queryBox = new TextBox
        {
            Header = Loc.T("파일 또는 폴더 이름", "File or folder name"),
            PlaceholderText = Loc.T("예: nginx, .log, config", "For example: nginx, .log, config"),
            MinWidth = 300,
            MaxLength = 128,
        };
        var queryDialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("원격 파일명 검색", "Search remote filenames"),
            Content = queryBox,
            PrimaryButtonText = Loc.T("검색", "Search"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        queryBox.TextChanged += (_, _) =>
            queryDialog.IsPrimaryButtonEnabled = IsValidSearchQuery(queryBox.Text);
        queryDialog.Opened += (_, _) => queryBox.Focus(FocusState.Programmatic);
        if (await ShowDialogSafelyAsync(queryDialog) != ContentDialogResult.Primary ||
            !IsCurrent(sftp, sessionVersion, initialNavigationVersion, CancellationToken.None))
            return;

        var query = queryBox.Text.Trim();
        CancelNavigation();
        var cts = new CancellationTokenSource();
        _navigationCts = cts;
        var navigationVersion = ++_navigationVersion;
        LoadingRing.IsActive = true;
        FileTree.IsEnabled = false;
        UpdateTransferButtons();
        ShowStatus(Loc.T(
            $"'{query}' 파일명을 검색하는 중…",
            $"Searching filenames for '{query}'…"), failed: false);
        try
        {
            var matches = await sftp.SearchByNameAsync(searchDirectory, query, 500, cts.Token);
            if (!IsCurrent(sftp, sessionVersion, navigationVersion, cts.Token))
                return;
            if (matches.Count == 0)
            {
                ShowStatus(Loc.T(
                    $"'{query}'과(와) 일치하는 파일명이 없습니다.",
                    $"No filenames match '{query}'."), failed: false);
                return;
            }

            var choices = matches.Select(match => new RemoteSearchChoice(
                match,
                $"[{(match.Entry.IsDirectory ? Loc.T("폴더", "DIR") : Loc.T("파일", "FILE"))}]  {match.RelativePath}"))
                .ToList();
            var results = new ListView
            {
                ItemsSource = choices,
                DisplayMemberPath = nameof(RemoteSearchChoice.Display),
                SelectionMode = ListViewSelectionMode.Single,
                MaxHeight = 420,
            };
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock
            {
                Text = Loc.T(
                    $"{searchDirectory} 아래에서 {matches.Count:N0}개를 찾았습니다. 열 항목을 선택하세요.",
                    $"Found {matches.Count:N0} item(s) below {searchDirectory}. Select one to open."),
                Foreground = ThemeResources.Brush(this, "TextMuted"),
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(results);
            if (matches.Count == 500)
            {
                content.Children.Add(new TextBlock
                {
                    Text = Loc.T(
                        "처음 500개 결과만 표시합니다. 검색어를 더 구체적으로 입력하세요.",
                        "Only the first 500 results are shown. Use a more specific query."),
                    Foreground = ThemeResources.Brush(this, "StatusAmber"),
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            var resultDialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T("검색 결과", "Search results"),
                Content = content,
                PrimaryButtonText = Loc.T("위치 열기", "Open location"),
                CloseButtonText = Loc.T("닫기", "Close"),
                DefaultButton = ContentDialogButton.Primary,
                IsPrimaryButtonEnabled = false,
            };
            var openRequestedByDoubleTap = false;
            results.SelectionChanged += (_, _) =>
                resultDialog.IsPrimaryButtonEnabled = results.SelectedItem is RemoteSearchChoice;
            results.DoubleTapped += (_, args) =>
            {
                if (results.SelectedItem is RemoteSearchChoice)
                {
                    args.Handled = true;
                    openRequestedByDoubleTap = true;
                    resultDialog.Hide();
                }
            };
            var dialogResult = await ShowDialogSafelyAsync(resultDialog);
            if ((dialogResult == ContentDialogResult.Primary || openRequestedByDoubleTap) &&
                results.SelectedItem is RemoteSearchChoice selected &&
                IsCurrent(sftp, sessionVersion, navigationVersion, cts.Token))
            {
                var destination = selected.Result.Entry.IsDirectory
                    ? selected.Result.Entry.FullPath
                    : RemotePath.GetDirectory(selected.Result.Entry.FullPath);
                await NavigateToPathAsync(destination);
            }
            else if (IsCurrent(sftp, sessionVersion, navigationVersion, cts.Token))
            {
                ShowStatus(null);
            }
        }
        catch (OperationCanceledException)
        {
            // Session changes and newer navigation requests supersede this search.
        }
        catch (Exception error)
        {
            if (IsCurrent(sftp, sessionVersion, navigationVersion, CancellationToken.None))
                ShowOperationError(Loc.T("원격 검색 실패", "Remote search failed"), error);
        }
        finally
        {
            if (navigationVersion == _navigationVersion)
            {
                LoadingRing.IsActive = false;
                FileTree.IsEnabled = _isAvailable && RootNodes.Count > 0 && _sftp is not null;
                UpdateTransferButtons();
            }
        }
    }

    private async void PathBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await NavigateToPathAsync(PathBox.Text);
    }

    private async Task EnsureLocalBrowserAsync()
    {
        if (_localInitialized)
        {
            ApplyLocalBrowserState();
            return;
        }

        await RunLocalNavigationAsync(() => LocalBrowser.InitializeAsync());
    }

    private Task NavigateLocalAsync(string path) =>
        RunLocalNavigationAsync(() => LocalBrowser.NavigateAsync(path));

    private Task RefreshLocalBrowserAsync() =>
        RunLocalNavigationAsync(() => LocalBrowser.RefreshAsync());

    private async Task RunLocalNavigationAsync(Func<Task<bool>> action)
    {
        var request = action();
        ApplyLocalBrowserState();
        await request;
        if (!string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath))
            _localInitialized = true;
        ApplyLocalBrowserState();
    }

    private void ApplyLocalBrowserState()
    {
        LocalLoadingRing.IsActive = LocalBrowser.IsLoading;
        LocalList.IsEnabled = !LocalBrowser.IsLoading;
        if (!LocalBrowser.IsLoading && !string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath))
        {
            LocalPathBox.Text = LocalBrowser.CurrentPath;
            _location.LocalPath = LocalBrowser.CurrentPath;
            SetDirectoryRoot(LocalDirectoryTree, Path.GetPathRoot(LocalBrowser.CurrentPath));
            SelectLoadedDirectory(LocalDirectoryTree, LocalBrowser.CurrentPath);
        }
        LocalParentButton.IsEnabled = LocalBrowser.CanNavigateParent && !LocalBrowser.IsLoading;
        ApplyBrowserNavigationState();
        LocalEmptyState.Visibility = !LocalBrowser.IsLoading &&
            LocalBrowser.Items.Count == 0 && string.IsNullOrWhiteSpace(LocalBrowser.ErrorMessage)
                ? Visibility.Visible
                : Visibility.Collapsed;
        LocalStatusText.Text = LocalBrowser.ErrorMessage ?? "";
        LocalStatusText.Visibility = string.IsNullOrWhiteSpace(LocalBrowser.ErrorMessage)
            ? Visibility.Collapsed
            : Visibility.Visible;
        UpdateTransferButtons();
    }

    private async void LocalParent_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath))
        {
            await EnsureLocalBrowserAsync();
            return;
        }

        await RunLocalNavigationAsync(() => LocalBrowser.NavigateParentAsync());
    }

    private async void LocalGoPath_Click(object sender, RoutedEventArgs e) =>
        await NavigateLocalAsync(LocalPathBox.Text);

    private async void LocalRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshDirectoryRoot(LocalDirectoryTree);
        await RefreshLocalBrowserAsync();
    }

    private async void LocalPathBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await NavigateLocalAsync(LocalPathBox.Text);
    }

    private async void ChooseLocalFolder_Click(object sender, RoutedEventArgs e)
    {
        if (OwnerWindowHandle == IntPtr.Zero)
        {
            ShowLocalStatus(Loc.T("폴더 선택 창을 열 수 없습니다.",
                "The folder picker is not available."));
            return;
        }

        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
            };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
                await NavigateLocalAsync(folder.Path);
        }
        catch (Exception error)
        {
            ShowLocalStatus(Loc.T("폴더 선택 창을 열 수 없습니다", "Could not open the folder picker") +
                $": {error.Message}");
        }
    }

    private async void LocalItem_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (LocalBrowser.IsLoading ||
            RowItem<LocalFileItemViewModel>(LocalList, e.OriginalSource) is not { IsDirectory: true } item)
            return;
        e.Handled = true;
        await NavigateLocalAsync(item.FullPath);
    }

    private async void LocalList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter ||
            LocalList.SelectedItem is not LocalFileItemViewModel { IsDirectory: true } item)
        {
            return;
        }

        e.Handled = true;
        await NavigateLocalAsync(item.FullPath);
    }

    private async void RemoteList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter ||
            FileTree.SelectedItem is not FileNode { IsDirectory: true } node ||
            !IsNodeCurrent(node))
        {
            return;
        }

        e.Handled = true;
        await NavigateToPathAsync(node.FullPath);
    }

    private void BrowserSelection_Changed(object sender, SelectionChangedEventArgs e) =>
        UpdateTransferButtons();

    private void UpdateTransferButtons()
    {
        if (LocalList is null || FileTree is null || UploadSelectedButton is null ||
            DownloadSelectedButton is null)
        {
            return;
        }

        var localCount = LocalList.SelectedItems.Count;
        var remoteCount = FileTree.SelectedItems.Count;
        var remoteReady = _isAvailable && !LoadingRing.IsActive && _sftp is not null && RootNodes.Count > 0;
        CompareFoldersButton.IsEnabled = remoteReady && !LocalBrowser.IsLoading && !string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath);
        UploadSelectedButton.IsEnabled = remoteReady && !LocalBrowser.IsLoading && localCount > 0;
        DownloadSelectedButton.IsEnabled = remoteReady && remoteCount > 0 &&
            !LocalBrowser.IsLoading && !string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath);
        UpdateTransferDestination(DownloadSelectedButton.IsEnabled ? remoteCount : 0, UploadSelectedButton.IsEnabled ? localCount : 0);
        ApplyBrowserNavigationState();
    }

    // Both lists can have a selection. Then both places are named, as each button has its own.
    private void UpdateTransferDestination(int downloads, int uploads)
    {
        var places = new List<string>();
        if (downloads > 0) places.Add(Loc.T($"{downloads}개 → {LocalBrowser.CurrentPath}", $"{downloads} → {LocalBrowser.CurrentPath}"));
        if (uploads > 0) places.Add(Loc.T($"{uploads}개 → {_currentPath}", $"{uploads} → {_currentPath}"));
        var text = places.Count > 0 ? string.Join(" · ", places)
            : Loc.T("파일을 선택하세요", "Select files");
        // The same text again would be read aloud again.
        if (TransferDestinationText.Text == text) return;
        TransferDestinationText.Text = text;
        ToolTipService.SetToolTip(TransferDestinationText, places.Count > 0 ? string.Join("\n", places) : null);
    }

    private async void UploadSelected_Click(object sender, RoutedEventArgs e) =>
        await QueueLocalUploadsAsync(LocalList.SelectedItems.OfType<LocalFileItemViewModel>().ToArray());

    private async void UploadLocalItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is LocalFileItemViewModel item)
            await QueueLocalUploadsAsync([item]);
    }

    private async Task QueueLocalUploadsAsync(IReadOnlyList<LocalFileItemViewModel> selected, string? targetDirectory = null)
    {
        var sftp = _sftp;
        var sessionVersion = _sessionVersion;
        if (!_isAvailable || sftp is null || RootNodes.Count == 0 || selected.Count == 0)
            return;

        // A navigation or collision dialog must never redirect an already requested batch.
        var remoteDirectory = targetDirectory ?? _currentPath;
        try
        {
            _ = await sftp.ListDirectoryAsync(remoteDirectory, _sessionCts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            if (ReferenceEquals(sftp, _sftp) && sessionVersion == _sessionVersion)
                ShowOperationError(Loc.T("대상 폴더를 열 수 없습니다", "Could not open target folder"), error);
            return;
        }
        if (!_isAvailable || !ReferenceEquals(_sftp, sftp) || sessionVersion != _sessionVersion) return;

        var jobs = new List<SftpQueuedJob>();
        var answers = CreateConflictAnswers();
        var candidates = selected
            .GroupBy(item => item.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();

        foreach (var item in candidates)
        {
            if (!_isAvailable || !ReferenceEquals(_sftp, sftp) || sessionVersion != _sessionVersion)
                return;
            if (item.IsDirectory && item.IsReparsePoint)
            {
                ShowStatus(Loc.T(
                    $"'{item.Name}'은(는) 연결된 폴더이므로 직접 업로드하지 않습니다.",
                    $"'{item.Name}' is a linked folder and was not uploaded directly."));
                continue;
            }
            if (!File.Exists(item.FullPath) && !Directory.Exists(item.FullPath))
            {
                ShowStatus(Loc.T($"'{item.Name}'을(를) 찾을 수 없습니다.",
                    $"'{item.Name}' no longer exists."));
                continue;
            }

            var destination = RemotePath.Combine(remoteDirectory, item.Name);
            jobs.Add(CreateSingleQueuedJob(sutty.Core.Sftp.SftpTransferDirection.Upload,
                item.FullPath, destination, item.Name, item.Size, CreateTransferOptions(RequestPolicy())));
        }
        await EnqueueTransfersAsync(jobs, sftp, sessionVersion, answers);
    }

    private async void DownloadSelected_Click(object sender, RoutedEventArgs e) =>
        await QueueRemoteDownloadsAsync(FileTree.SelectedItems.OfType<FileNode>().ToArray());

    private async void DownloadRemoteItemToLocal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is FileNode node)
            await QueueRemoteDownloadsAsync([node]);
    }

    private async Task QueueRemoteDownloadsAsync(IReadOnlyList<FileNode> selected, string? targetDirectory = null)
    {
        var sftp = _sftp;
        var sessionVersion = _sessionVersion;
        var localDirectory = targetDirectory ?? LocalBrowser.CurrentPath;
        if (!_isAvailable || sftp is null || selected.Count == 0 ||
            string.IsNullOrWhiteSpace(localDirectory))
        {
            return;
        }

        var jobs = new List<SftpQueuedJob>();
        var answers = CreateConflictAnswers();
        var candidates = selected
            .Where(IsNodeCurrent)
            .GroupBy(node => node.FullPath, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();

        foreach (var node in candidates)
        {
            if (!_isAvailable || !ReferenceEquals(_sftp, sftp) || sessionVersion != _sessionVersion)
                return;
            if (!LocalFilePathRules.TryResolveDirectChild(
                    localDirectory,
                    node.Name,
                    out var localPath))
            {
                ShowStatus(Loc.T(
                    $"'{node.Name}'은(는) Windows 파일명으로 안전하게 저장할 수 없습니다.",
                    $"'{node.Name}' cannot be stored safely as a Windows filename."));
                continue;
            }

            jobs.Add(CreateSingleQueuedJob(sutty.Core.Sftp.SftpTransferDirection.Download,
                node.FullPath, localPath, node.Name, node.Entry.Size, CreateTransferOptions(RequestPolicy())));
        }
        await EnqueueTransfersAsync(jobs, sftp, sessionVersion, answers);
    }

    private static bool IsDirectChildPath(string directory, string path)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
                Path.GetDirectoryName(Path.GetFullPath(path)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or ArgumentException or
                                      NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void CopyLocalPath_Click(object sender, RoutedEventArgs e)
    {
        // The helper copes with a clipboard that another program holds open.
        if ((sender as FrameworkElement)?.Tag is LocalFileItemViewModel item) ClipboardHelper.CopyText(item.FullPath);
    }

    private void ShowLocalStatus(string? message)
    {
        LocalStatusText.Text = message ?? "";
        LocalStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void Node_DragOver(object sender, DragEventArgs e)
    {
        if (!CanAcceptLocalUpload(e.DataView)) return;
        if ((sender as FrameworkElement)?.DataContext is FileNode candidate &&
            (!IsNodeCurrent(candidate) || candidate.Entry.IsSymbolicLink)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        if ((sender as FrameworkElement)?.DataContext is FileNode node)
            e.DragUIOverride.Caption = Loc.T($"{node.DirectoryPath}에 업로드", $"Upload to {node.DirectoryPath}");
        e.Handled = true;
    }

    private async void Node_Drop(object sender, DragEventArgs e)
    {
        if (!CanAcceptLocalUpload(e.DataView)) return;
        e.Handled = true;
        await HandleDropAsync(e, (sender as FrameworkElement)?.DataContext as FileNode);
    }

    private void Tree_DragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || !CanAcceptLocalUpload(e.DataView)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = Loc.T($"{_currentPath}에 업로드", $"Upload to {_currentPath}");
    }

    private async void Tree_Drop(object sender, DragEventArgs e)
    {
        if (e.Handled || !CanAcceptLocalUpload(e.DataView)) return;
        e.Handled = true;
        await HandleDropAsync(e, null);
    }

    private async Task HandleDropAsync(DragEventArgs e, FileNode? targetNode)
    {
        var sftp = _sftp;
        var sessionVersion = _sessionVersion;
        if (sftp is null || RootNodes.Count == 0) return;
        if (targetNode is not null && (!IsNodeCurrent(targetNode) || targetNode.Entry.IsSymbolicLink)) return;
        var directory = targetNode?.DirectoryPath ?? _currentPath;
        var deferral = e.GetDeferral();
        try
        {
            if (e.DataView.Contains(LocalDragFormat))
            {
                var payload = await ReadBrowserDragAsync(e.DataView, LocalDragFormat);
                if (payload is not null) await QueueLocalUploadsAsync(payload.LocalItems, directory);
                return;
            }

            var items = await e.DataView.GetStorageItemsAsync();
            if (!_isAvailable || !ReferenceEquals(_sftp, sftp) || sessionVersion != _sessionVersion) return;
            var localItems = new List<LocalFileItemViewModel>();
            foreach (var item in items.Where(item => item is StorageFile or StorageFolder && !string.IsNullOrWhiteSpace(item.Path)))
            {
                try
                {
                    FileSystemInfo info = item is StorageFolder ? new DirectoryInfo(item.Path) : new FileInfo(item.Path);
                    var attributes = info.Attributes;
                    localItems.Add(new LocalFileItemViewModel(new LocalFileEntry(info.Name, info.FullName,
                        item is StorageFolder, info is FileInfo file ? file.Length : 0, info.LastWriteTime,
                        LocalLink.IsLink(info), (attributes & System.IO.FileAttributes.Hidden) != 0)));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    ShowOperationError(Loc.T($"'{item.Name}'을(를) 읽을 수 없습니다", $"Could not read '{item.Name}'"), error);
                }
            }
            await QueueLocalUploadsAsync(localItems, directory);
        }
        catch (Exception error)
        {
            if (ReferenceEquals(_sftp, sftp) && sessionVersion == _sessionVersion)
                ShowOperationError(Loc.T("드롭한 파일을 읽을 수 없습니다", "Could not read dropped files"), error);
        }
        finally { deferral.Complete(); }
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { CanDownload: true } node || !IsNodeCurrent(node) ||
            _sftp is not { } sftp) return;
        var sessionVersion = _sessionVersion;
        if (OwnerWindowHandle == IntPtr.Zero)
        {
            ShowStatus(Loc.T("다운로드 창을 열 수 없습니다.", "The download picker is not available."));
            return;
        }

        string? localPath;
        try
        {
            if (node.IsDirectory)
            {
                var folderPicker = new FolderPicker
                {
                    SuggestedStartLocation = PickerLocationId.Downloads,
                };
                folderPicker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(folderPicker, OwnerWindowHandle);
                var selectedFolder = await folderPicker.PickSingleFolderAsync();
                // The server chose the name. It must not lead out of the folder that was picked.
                localPath = null;
                if (!string.IsNullOrWhiteSpace(selectedFolder?.Path) &&
                    !LocalFilePathRules.TryResolveDirectChild(selectedFolder.Path, node.Name, out localPath))
                {
                    ShowStatus(Loc.T(
                        $"'{node.Name}'은(는) Windows 파일명으로 안전하게 저장할 수 없습니다.",
                        $"'{node.Name}' cannot be stored safely as a Windows filename."));
                    return;
                }
            }
            else
            {
                var extension = Path.GetExtension(node.Name);
                // The desktop picker returns a path without creating a placeholder;
                // staging and collision handling belong to the transfer pipeline.
                var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(
                    Microsoft.UI.Win32Interop.GetWindowIdFromWindow(OwnerWindowHandle))
                {
                    SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.Downloads,
                    SuggestedFileName = node.Name,
                    ShowOverwritePrompt = false,
                };
                if (!string.IsNullOrEmpty(extension))
                    picker.DefaultFileExtension = extension;
                picker.FileTypeChoices.Add(Loc.T("파일", "File"),
                    [string.IsNullOrEmpty(extension) ? "*" : extension]);
                localPath = (await picker.PickSaveFileAsync())?.Path;
            }
        }
        catch (Exception ex)
        {
            if (_isAvailable && ReferenceEquals(_sftp, sftp) && sessionVersion == _sessionVersion)
                ShowOperationError(Loc.T("다운로드 창을 열 수 없습니다", "Could not open the download picker"), ex);
            return;
        }

        if (localPath is null || !_isAvailable || !ReferenceEquals(_sftp, sftp) ||
            sessionVersion != _sessionVersion) return;
        if (string.IsNullOrWhiteSpace(localPath))
        {
            ShowStatus(Loc.T("이 위치는 직접 파일 경로를 제공하지 않아 다운로드할 수 없습니다.",
                "This location does not provide a direct file path for downloads."));
            return;
        }
        var job = CreateSingleQueuedJob(sutty.Core.Sftp.SftpTransferDirection.Download,
            node.FullPath, localPath, node.Name, node.Entry.Size, CreateTransferOptions(RequestPolicy()));
        await EnqueueTransfersAsync([job], sftp, sessionVersion, CreateConflictAnswers());
    }

    private async Task EnqueueTransfersAsync(
        IReadOnlyList<SftpQueuedJob> jobs, ISftpService sftp, int version, SftpConflictAnswers answers)
    {
        if (jobs.Count == 0 || !ReferenceEquals(sftp, _sftp) || version != _sessionVersion) return;
        foreach (var job in jobs) _conflictAnswers[job.Id] = answers;
        try { await Task.Run(() => _transferQueue.EnqueueBatch(jobs)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            ShowOperationError(Loc.T("선택한 전송을 큐에 저장하지 못했습니다", "Could not queue this selection"), error);
            return;
        }

        // The commit belongs to the original target even if the user navigated away while writing.
        if (!ReferenceEquals(sftp, _sftp) || version != _sessionVersion) return;
        var workers = new List<Task>(jobs.Count);
        var existingRows = Transfers.Where(item => item.QueueJobId is not null)
            .ToDictionary(item => item.QueueJobId!, StringComparer.Ordinal);
        foreach (var job in jobs)
        {
            var direction = job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                ? UiSftpTransferDirection.Upload : UiSftpTransferDirection.Download;
            var row = existingRows.GetValueOrDefault(job.Id) ??
                TryAddTransfer(ResolveQueuedTransferName(job), job.SourcePath, job.DestinationPath,
                    job.Targets[0].TotalBytes, direction, job.Id);
            if (row is not null && !_liveWorkerJobIds.Contains(job.Id))
                workers.Add(ResumeSingleQueuedJobAsync(job, row, sftp, version, null, batch: true));
        }
        ShowStatus(Loc.T($"{jobs.Count:N0}개 전송을 큐에 저장했습니다.", $"Queued {jobs.Count:N0} transfers."), failed: false);
        await Task.WhenAll(workers);
        if (ReferenceEquals(sftp, _sftp) && version == _sessionVersion)
        {
            if (jobs[0].Direction == sutty.Core.Sftp.SftpTransferDirection.Upload)
                await NavigateToPathAsync(_currentPath);
            else if (_localInitialized)
                await RefreshLocalBrowserAsync();
            RefreshRestoredTransfers();
        }
    }

    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { IsDirectory: true } node || !IsNodeCurrent(node) ||
            _sftp is null)
        {
            return;
        }

        await CreateRemoteFolderAsync(node.FullPath);
    }

    private async void NewFolderInCurrentPath_Click(object sender, RoutedEventArgs e) =>
        await CreateRemoteFolderAsync(_currentPath);

    private async Task CreateRemoteFolderAsync(string parentPath)
    {
        if (!_isAvailable || _sftp is not { } sftp || RootNodes.Count == 0)
            return;

        var version = _sessionVersion;
        var token = _sessionCts.Token;
        var name = await PromptForNameAsync(
            Loc.T("새 폴더", "New folder"), "", Loc.T("만들기", "Create"));
        if (name is null || !_isAvailable || token.IsCancellationRequested ||
            !ReferenceEquals(_sftp, sftp) || version != _sessionVersion) return;
        try
        {
            await sftp.CreateDirectoryAsync(RemotePath.Combine(parentPath, name), token);
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                await NavigateToPathAsync(_currentPath);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                ShowOperationError(Loc.T("폴더 만들기 실패", "Could not create folder"), ex);
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { CanModify: true } node || !IsNodeCurrent(node) ||
            _sftp is not { } sftp) return;
        var version = _sessionVersion;
        var token = _sessionCts.Token;
        var name = await PromptForNameAsync(
            Loc.T("이름 바꾸기", "Rename"), node.Name, Loc.T("변경", "Rename"));
        if (name is null || name == node.Name || !_isAvailable || token.IsCancellationRequested ||
            !ReferenceEquals(_sftp, sftp) || version != _sessionVersion) return;
        var destination = RemotePath.Combine(RemotePath.GetDirectory(node.FullPath), name);
        try
        {
            await sftp.MoveAsync(node.FullPath, destination, token);
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                await NavigateToPathAsync(_currentPath);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                ShowOperationError(Loc.T("이름 변경 실패", "Rename failed"), ex);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { CanModify: true } node || !IsNodeCurrent(node) ||
            _sftp is not { } sftp) return;
        var version = _sessionVersion;
        var token = _sessionCts.Token;
        try
        {
            if (node.IsDirectory)
            {
                var preview = await sftp.PreviewDeleteAsync(node.FullPath, token);
                if (!_isAvailable || token.IsCancellationRequested ||
                    !ReferenceEquals(_sftp, sftp) || version != _sessionVersion)
                    return;
                if (!await ConfirmRecursiveDeleteAsync(node, preview))
                    return;
                if (!_isAvailable || token.IsCancellationRequested ||
                    !ReferenceEquals(_sftp, sftp) || version != _sessionVersion)
                {
                    return;
                }
                await sftp.DeletePathRecursiveAsync(node.FullPath, token);
            }
            else
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = Loc.T("원격 파일 삭제", "Delete remote file"),
                    Content = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text = $"{_remoteTarget}\n{node.FullPath}\n\n" + Loc.T(
                            "이 파일을 삭제할까요? 이 작업은 되돌릴 수 없습니다.",
                            "Delete this file? This cannot be undone."),
                    },
                    PrimaryButtonText = Loc.T("삭제", "Delete"),
                    CloseButtonText = Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await ShowDialogSafelyAsync(dialog) != ContentDialogResult.Primary) return;
                if (!_isAvailable || token.IsCancellationRequested ||
                    !ReferenceEquals(_sftp, sftp) || version != _sessionVersion) return;
                await sftp.DeleteFileAsync(node.FullPath, token);
            }
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                await NavigateToPathAsync(_currentPath);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                ShowOperationError(Loc.T("삭제 실패", "Delete failed"), ex);
        }
    }

    private async void MoveTo_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { CanModify: true } node || !IsNodeCurrent(node) ||
            _sftp is not { } sftp)
        {
            return;
        }

        var version = _sessionVersion;
        var token = _sessionCts.Token;
        var destination = await PromptForRemotePathAsync(node.FullPath);
        if (destination is null || destination == RemotePath.Normalize(node.FullPath) ||
            !_isAvailable || token.IsCancellationRequested ||
            !ReferenceEquals(_sftp, sftp) || version != _sessionVersion)
        {
            return;
        }

        try
        {
            await sftp.MoveAsync(node.FullPath, destination, token);
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                await NavigateToPathAsync(_currentPath);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                ShowOperationError(Loc.T("원격 이동 실패", "Remote move failed"), error);
        }
    }

    private async void ChangePermissions_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { CanModify: true } node || !IsNodeCurrent(node) ||
            _sftp is not { } sftp) return;
        var version = _sessionVersion;
        var token = _sessionCts.Token;
        int? currentMode = null;
        try { currentMode = await sftp.GetPermissionsAsync(node.FullPath, token); }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            // The user can still enter a mode, but nothing is suggested that would open up the file.
            System.Diagnostics.Debug.WriteLine($"Remote permissions unknown: {error.GetType().Name}");
        }
        if (!_isAvailable || token.IsCancellationRequested ||
            !ReferenceEquals(_sftp, sftp) || version != _sessionVersion) return;
        var currentText = currentMode is { } known ? Convert.ToString(known, 8).PadLeft(4, '0') : "";
        var modeBox = new TextBox
        {
            Text = currentText,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            Header = Loc.T("Unix 권한 (8진수)", "Unix permissions (octal)"),
            PlaceholderText = "0755",
            MinWidth = 240,
            MaxLength = 4,
        };
        var recursive = new CheckBox
        {
            Content = Loc.T("하위 항목에도 적용 (심볼릭 링크 제외)",
                "Apply to descendants (symbolic links excluded)"),
            Visibility = node.IsDirectory ? Visibility.Visible : Visibility.Collapsed,
        };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = Loc.T(
                $"{node.FullPath}의 권한을 변경합니다. 현재 권한: {(currentText.Length > 0 ? currentText : "확인할 수 없음")}. 서버 권한 정책에 따라 실패할 수 있습니다.",
                $"Change permissions for {node.FullPath}. Current: {(currentText.Length > 0 ? currentText : "unknown")}. Server permissions can reject this operation."),
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(modeBox);
        content.Children.Add(recursive);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("원격 권한 변경", "Change remote permissions"),
            Content = content,
            PrimaryButtonText = Loc.T("적용", "Apply"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = TryParseUnixMode(modeBox.Text, out _),
        };
        modeBox.TextChanged += (_, _) =>
            dialog.IsPrimaryButtonEnabled = TryParseUnixMode(modeBox.Text, out _);
        dialog.Opened += (_, _) =>
        {
            modeBox.Focus(FocusState.Programmatic);
            modeBox.SelectAll();
        };

        if (await ShowDialogSafelyAsync(dialog) != ContentDialogResult.Primary ||
            !TryParseUnixMode(modeBox.Text, out var unixMode) ||
            !_isAvailable || token.IsCancellationRequested ||
            !ReferenceEquals(_sftp, sftp) || version != _sessionVersion)
        {
            return;
        }

        try
        {
            await sftp.ChangePermissionsAsync(node.FullPath, unixMode, recursive.IsChecked == true, token);
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                await NavigateToPathAsync(_currentPath);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_sftp, sftp) && version == _sessionVersion)
                ShowOperationError(Loc.T("권한 변경 실패", "Permission change failed"), ex);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is { } node && IsNodeCurrent(node)) ClipboardHelper.CopyText(node.FullPath);
    }

    private void OpenTerminalHere_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFrom(sender) is not { } node || !IsNodeCurrent(node)) return;
        OpenTerminalHereRequested?.Invoke(this, node.DirectoryPath);
    }

    private void CancelTransfer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SftpTransferItemVm transfer)
            transfer.Cancel(userInitiated: true);
    }

    private void PauseTransfer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SftpTransferItemVm transfer)
            transfer.Pause();
    }

    private void ResumePausedTransfer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not SftpTransferItemVm paused ||
            paused.State != SftpTransferState.Paused ||
            string.IsNullOrWhiteSpace(paused.QueueJobId) ||
            _sftp is not { } sftp || _session is null)
        {
            return;
        }

        SftpQueuedJob? job;
        try { job = _transferQueue.Get(paused.QueueJobId); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowOperationError(Loc.T("전송 큐를 읽을 수 없습니다", "Could not read the transfer queue"), error);
            return;
        }
        var identity = CurrentSftpPersistenceId();
        if (job is null || job.Mode != SftpQueueMode.Single ||
            !job.Targets.Any(target => IsMatchingTarget(target, identity)))
        {
            ShowStatus(Loc.T("재개할 전송 정보를 찾을 수 없습니다.", "The paused transfer could not be found."));
            return;
        }

        var target = job.Targets.Single(item => IsMatchingTarget(item, identity));
        if (!_transferQueue.TryAcquireRetryTargetLease(
                job.Id,
                target.Id,
                _targetLeaseOwnerToken,
                out var targetLease))
        {
            ShowStatus(Loc.T("이 전송은 이미 실행 중이거나 완료되었습니다.",
                "This transfer is already running or finished."), failed: false);
            return;
        }

        try
        {
            var sessionVersion = _sessionVersion;
            Transfers.Remove(paused);
            paused.Dispose();
            var transfer = TryAddTransfer(
                job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                    ? Path.GetFileName(job.SourcePath.TrimEnd(
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar))
                    : RemotePath.GetName(job.SourcePath),
                job.SourcePath,
                job.DestinationPath,
                target.TotalBytes,
                job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                    ? UiSftpTransferDirection.Upload
                    : UiSftpTransferDirection.Download,
                job.Id);
            if (transfer is null)
                return;

            _ = ResumeSingleQueuedJobAsync(
                job, transfer, sftp, sessionVersion, targetLease!);
            targetLease = null;
        }
        finally
        {
            targetLease?.Dispose();
        }
    }

    public void CancelTransfersForSession(ISshSession session, bool userInitiated)
    {
        if (!ReferenceEquals(_session, session))
            return;
        foreach (var transfer in Transfers.Where(item => item.CanCancel).ToList())
            transfer.Cancel(userInitiated);
    }

    private void RefreshRestoredTransfers()
    {
        if (_session is not
            {
                State: SessionState.Connected,
                SftpState: SftpConnectionState.Ready,
            })
        {
            ResumeRestoredButton.Visibility = Visibility.Collapsed;
            return;
        }

        var identity = CurrentSftpPersistenceId();
        IReadOnlyList<SftpQueuedJob> jobs;
        try
        {
            jobs = _transferQueue.RecoverIncomplete()
                .Where(job => job.Mode == SftpQueueMode.Single &&
                              job.Targets.Any(target => IsMatchingTarget(target, identity)))
                .ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowOperationError(
                Loc.T("전송 큐를 복원할 수 없습니다", "Could not restore the transfer queue"),
                error);
            ResumeRestoredButton.Visibility = Visibility.Collapsed;
            return;
        }

        var existingIds = Transfers.Select(item => item.QueueJobId).ToHashSet(StringComparer.Ordinal);
        foreach (var job in jobs)
        {
            if (existingIds.Contains(job.Id))
                continue;
            var target = job.Targets.Single(item => IsMatchingTarget(item, identity));
            var direction = job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                ? UiSftpTransferDirection.Upload
                : UiSftpTransferDirection.Download;
            var name = job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                ? Path.GetFileName(job.SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : RemotePath.GetName(job.SourcePath);
            var restoredTransfer = TryAddTransfer(
                string.IsNullOrWhiteSpace(name) ? Loc.T("복원된 전송", "Restored transfer") : name,
                job.SourcePath,
                job.DestinationPath,
                target.TotalBytes,
                direction,
                job.Id);
            restoredTransfer?.RestoreProgress(target.BytesTransferred);
            if (job.RequiresEditReview && restoredTransfer is not null)
            {
                restoredTransfer.AllowsPause = false;
                restoredTransfer.Fail(Loc.T("편집본과 현재 원격 파일을 확인하고 다시 반영하세요. 보관 폴더에서 편집본을 복구할 수 있습니다.",
                    "Review the working copy and current remote file before uploading again. Copies are available in the recovery folder."));
            }
        }

        ReconcileRestoredTransferRows(jobs);
        if (_transferQueue.DamagedCopyPath is { } damaged && damaged != _shownDamagedQueue)
        {
            _shownDamagedQueue = damaged;
            ShowStatus(TransferCenterPanel.DescribeDamagedQueue(damaged));
        }
    }

    private string? _shownDamagedQueue;

    private void ResumeRestoredTransfers_Click(object sender, RoutedEventArgs e)
    {
        if (_sftp is not { } sftp || _session is null)
            return;
        var identity = CurrentSftpPersistenceId();
        var sessionVersion = _sessionVersion;
        IReadOnlyList<SftpQueuedJob> jobs;
        try
        {
            jobs = _transferQueue.RecoverIncomplete()
                .Where(job => job.Mode == SftpQueueMode.Single &&
                              job.Targets.Any(target => IsMatchingTarget(target, identity)))
                .ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowOperationError(
                Loc.T("전송 큐를 복원할 수 없습니다", "Could not restore the transfer queue"),
                error);
            return;
        }
        ReconcileRestoredTransferRows(jobs);
        var alreadyResuming = false;
        foreach (var job in jobs)
        {
            if (job.RequiresEditReview || _liveWorkerJobIds.Contains(job.Id)) continue;
            var transfer = Transfers.FirstOrDefault(item => item.QueueJobId == job.Id);
            if (transfer?.State is SftpTransferState.Running or SftpTransferState.Cancelling)
                continue;

            var target = job.Targets.Single(item => IsMatchingTarget(item, identity));
            if (!_transferQueue.TryAcquireRetryTargetLease(
                    job.Id,
                    target.Id,
                    _targetLeaseOwnerToken,
                    out var targetLease))
            {
                alreadyResuming = true;
                continue;
            }

            try
            {
                if (transfer is not null && transfer.State != SftpTransferState.Queued)
                {
                    Transfers.Remove(transfer);
                    transfer.Dispose();
                    transfer = null;
                }
                transfer ??= TryAddTransfer(
                    job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                        ? Path.GetFileName(job.SourcePath.TrimEnd(
                            Path.DirectorySeparatorChar,
                            Path.AltDirectorySeparatorChar))
                        : RemotePath.GetName(job.SourcePath),
                    job.SourcePath,
                    job.DestinationPath,
                    target.TotalBytes,
                    job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                        ? UiSftpTransferDirection.Upload
                        : UiSftpTransferDirection.Download,
                    job.Id);
                if (transfer is null)
                    continue;

                _ = ResumeSingleQueuedJobAsync(
                    job, transfer, sftp, sessionVersion, targetLease!);
                targetLease = null;
            }
            finally
            {
                targetLease?.Dispose();
            }
        }

        if (alreadyResuming)
            ShowStatus(Loc.T("일부 전송은 이미 실행 중이거나 완료되었습니다.",
                "Some transfers are already running or finished."), failed: false);
    }

    private void ReconcileRestoredTransferRows(IReadOnlyList<SftpQueuedJob> jobs)
    {
        var durableJobIds = jobs
            .Select(job => job.Id)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var stale in Transfers.Where(transfer =>
                     transfer.State == SftpTransferState.Queued &&
                     !string.IsNullOrWhiteSpace(transfer.QueueJobId) &&
                     !durableJobIds.Contains(transfer.QueueJobId)).ToList())
        {
            Transfers.Remove(stale);
            stale.Dispose();
        }

        ResumeRestoredButton.Visibility = jobs.Any(job => !job.RequiresEditReview)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async Task ResumeSingleQueuedJobAsync(
        SftpQueuedJob job,
        SftpTransferItemVm transfer,
        ISftpService sftp,
        int sessionVersion,
        IDisposable? targetLease,
        bool batch = false)
    {
        var workerAcquired = false;
        // Only a job that the user goes on with has its lease already.
        var continues = targetLease is not null;
        IDisposable? admission = null;
        _liveWorkerJobIds.Add(job.Id);
        try
        {
            var token = transfer.Token;
            var limit = SettingsService.Current.SftpTransferWorkers;
            admission = await SftpQueueAdmission.Default.EnterAsync(job, limit, token);
            workerAcquired = _transferWorkerGate.Wait(0, token);
            if (!workerAcquired && (limit == 1 || sftp is not SshNetSftpService))
            {
                await _transferWorkerGate.WaitAsync(token);
                workerAcquired = true;
            }
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_sftp, sftp) || sessionVersion != _sessionVersion)
                throw new OperationCanceledException(token);
            if (targetLease is null && !_transferQueue.TryAcquireRetryTargetLease(
                    job.Id, job.Targets[0].Id, _targetLeaseOwnerToken, out targetLease, pendingOnly: true))
            {
                Transfers.Remove(transfer);
                return;
            }
            if (job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload &&
                !File.Exists(job.SourcePath) && !Directory.Exists(job.SourcePath))
            {
                throw new FileNotFoundException(
                    Loc.T("업로드 원본이 더 이상 존재하지 않습니다.",
                        "The upload source no longer exists."),
                    job.SourcePath);
            }
            transfer.Start();
            UpdateQueuedTransfer(job, SftpQueueTargetState.Running);
            var durableProgress = new DurableProgressState();
            var progress = CreateQueuedTransferProgress(job, transfer, durableProgress);
            // A job that is resumed after a restart belongs to no open request, so it asks for itself.
            if (!_conflictAnswers.TryGetValue(job.Id, out var answers))
                _conflictAnswers[job.Id] = answers = CreateConflictAnswers();
            var options = job.Options with
            {
                JobId = job.Id,
                AskConflict = answers.DecideAsync,
                AskRestart = continues ? SftpConflictDialog.CreateRestartQuestion(DispatcherQueue, () => XamlRoot ?? _dialogRoot) : null,
                ExpectsPartial = continues && SftpTransferQueueStore.HasEarlierProgress(job.Targets[0]),
            };
            Task<SftpTransferResult> TransferAsync(ISftpService service, CancellationToken cancellation) =>
                job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                    ? service.UploadPathAsync(job.SourcePath, job.DestinationPath, options, progress, cancellation)
                    : service.DownloadPathAsync(job.SourcePath, job.DestinationPath, options, progress, cancellation);
            var result = workerAcquired
                ? await TransferAsync(sftp, token)
                : await ((SshNetSftpService)sftp).RunIndependentTransferAsync(TransferAsync, token);
            transfer.Complete(result);
            _conflictAnswers.Remove(job.Id);
            UpdateQueuedTransfer(job, SftpQueueTargetState.Succeeded,
                bytesTransferred: result.BytesTransferred, totalBytes: durableProgress.TotalBytes, result: result);
            if (batch) return;
            if (job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload &&
                ReferenceEquals(_sftp, sftp) && sessionVersion == _sessionVersion)
            {
                await NavigateToPathAsync(_currentPath);
            }
            else if (job.Direction == sutty.Core.Sftp.SftpTransferDirection.Download &&
                     _localInitialized &&
                     IsDirectChildPath(LocalBrowser.CurrentPath, job.DestinationPath))
            {
                await RefreshLocalBrowserAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // A queued row may have been cancelled or claimed by another window before its turn.
            if (targetLease is null && !transfer.UserCancellationRequested && !transfer.PauseRequested)
                return;
            if (targetLease is null && !_transferQueue.TryAcquireRetryTargetLease(
                    job.Id, job.Targets[0].Id, _targetLeaseOwnerToken, out targetLease, pendingOnly: true))
                return;
            if (transfer.PauseRequested)
            {
                transfer.MarkPaused();
                UpdateQueuedTransfer(job, SftpQueueTargetState.Paused);
            }
            else
            {
                transfer.MarkCancelled();
                UpdateQueuedTransfer(
                    job,
                    transfer.UserCancellationRequested
                        ? SftpQueueTargetState.Cancelled
                        : SftpQueueTargetState.Interrupted);
            }
        }
        catch (SftpTransferConflictException) when (targetLease is not null)
        {
            // The user dismissed the question about a taken name.
            transfer.MarkCancelled();
            UpdateQueuedTransfer(job, SftpQueueTargetState.Cancelled);
        }
        catch (Exception error)
        {
            transfer.Fail(error.Message);
            if (targetLease is not null)
                UpdateQueuedTransfer(job, SftpQueueTargetState.Failed, error.Message);
            if (ReferenceEquals(_sftp, sftp) && sessionVersion == _sessionVersion)
            {
                // A queue filter may hide the failed item. Keep its identity in the live
                // notice and the full diagnostic on the row and in the notice tooltip.
                var action = transfer.Direction == UiSftpTransferDirection.Download
                    ? Loc.T("받기 실패", "Download failed")
                    : Loc.T("올리기 실패", "Upload failed");
                ShowStatus($"{action} · {transfer.Name}", detail: error.Message);
            }
        }
        finally
        {
            _liveWorkerJobIds.Remove(job.Id);
            targetLease?.Dispose();
            if (workerAcquired) _transferWorkerGate.Release();
            admission?.Dispose();
            if (transfer.State != SftpTransferState.Paused)
                transfer.Dispose();
            if (!batch) RefreshRestoredTransfers();
        }
    }

    private SftpQueuedJob CreateSingleQueuedJob(
        sutty.Core.Sftp.SftpTransferDirection direction,
        string sourcePath,
        string destinationPath,
        string displayName,
        long totalBytes,
        SftpTransferOptions options) => new()
    {
        Mode = SftpQueueMode.Single,
        Direction = direction,
        SourcePath = sourcePath,
        DestinationPath = destinationPath,
        Options = options,
        State = SftpQueueJobState.Pending,
        Targets =
        [
            new SftpQueuedTarget
            {
                Id = CurrentSftpPersistenceId(),
                DisplayName = _session is { } session
                    ? $"{session.Info.Title} · {session.Info.Username}@{session.Info.Host}:{session.Info.Port}"
                    : displayName,
                SourcePath = sourcePath,
                DestinationPath = destinationPath,
                TotalBytes = Math.Max(0, totalBytes),
                State = SftpQueueTargetState.Pending,
            },
        ],
    };

    private string CurrentSftpPersistenceId()
    {
        var session = _session ?? throw new InvalidOperationException("An SSH session is required.");
        return SftpEndpointIdentity.Create(session.Info.Host, session.Info.Port, session.Info.Username,
            session.NegotiatedInfo?.HostKeySha256Fingerprint);
    }

    private bool IsMatchingTarget(SftpQueuedTarget target, string currentId)
    {
        if (target.Id == currentId) return true;
        // Older queue rows used a mutable profile id. Match the recorded endpoint as well.
        return _session is { } session && target.Id == LegacySftpPersistenceId() &&
            target.DisplayName.EndsWith($" · {session.Info.Username}@{session.Info.Host}:{session.Info.Port}", StringComparison.Ordinal);
    }

    private string LegacySftpPersistenceId()
    {
        if (_session is null)
            throw new InvalidOperationException("An SSH session is required for a durable SFTP job.");
        return !string.IsNullOrWhiteSpace(_session.Info.SavedHostId)
            ? $"profile:{_session.Info.SavedHostId}"
            : $"endpoint:{_session.Info.Username.Trim().ToLowerInvariant()}@" +
              $"{_session.Info.Host.Trim().ToLowerInvariant()}:{_session.Info.Port}";
    }

    private void UpdateQueuedTransfer(
        SftpQueuedJob job,
        SftpQueueTargetState state,
        string? error = null,
        long bytesTransferred = 0,
        long totalBytes = 0,
        SftpTransferPhase? phase = null,
        SftpTransferResult? result = null)
    {
        try
        {
            _transferQueue.UpdateTarget(
                job.Id,
                job.Targets[0].Id,
                state,
                bytesTransferred,
                totalBytes,
                error: error,
                phase: phase, result: result);
        }
        catch (Exception persistenceError) when (persistenceError is IOException or
                                                   UnauthorizedAccessException or
                                                   ArgumentException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"SFTP queue update failed: {persistenceError.GetType().Name}");
        }
    }

    private SftpTransferItemVm? TryAddTransfer(
        string name,
        string source,
        string destination,
        long size,
        UiSftpTransferDirection direction,
        string? queueJobId = null)
    {
        var transfer = new SftpTransferItemVm(
            name, source, destination, size, direction, queueJobId);
        Transfers.Add(transfer);
        return transfer;
    }

    private static SftpTransferOptions CreateTransferOptions(SftpConflictPolicy conflictPolicy)
    {
        var settings = SettingsService.Current;
        return new SftpTransferOptions
        {
            Overwrite = conflictPolicy is SftpConflictPolicy.Overwrite or SftpConflictPolicy.NewerOnly,
            ConflictPolicy = conflictPolicy,
            Resume = true,
            VerifyChecksum = string.Equals(
                settings.SftpVerificationMode,
                "Sha256",
                StringComparison.OrdinalIgnoreCase),
            RetryEnabled = settings.SftpRetryEnabled,
            MaxRetries = settings.SftpRetryCount,
        };
    }

    // The answers of each transfer request, by its jobs. In memory only.
    private readonly Dictionary<string, SftpConflictAnswers> _conflictAnswers = new(StringComparer.Ordinal);

    // The panel can be out of sight when a running transfer has a question.
    private XamlRoot? _dialogRoot;

    private SftpConflictAnswers CreateConflictAnswers() => SftpConflictDialog.CreateAnswers(
        DispatcherQueue, () => XamlRoot ?? _dialogRoot);

    private static SftpConflictPolicy RequestPolicy() => SftpConflictDialog.RequestPolicy;

    private async Task<bool> ConfirmRecursiveDeleteAsync(
        FileNode node,
        SftpDeletePreview preview)
    {
        var paths = preview.PreviewPaths.Count == 0
            ? Loc.T("(비어 있음)", "(empty)")
            : string.Join(Environment.NewLine, preview.PreviewPaths.Select(path => $"• {path}"));
        var acknowledgement = new CheckBox
        {
            Content = Loc.T("이 폴더와 모든 하위 항목을 영구 삭제함을 이해했습니다.",
                "I understand this permanently deletes the folder and all descendants."),
        };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = Loc.T(
                $"{_remoteTarget}\n'{node.FullPath}'에서 파일 {preview.FileCount:N0}개, 폴더 {preview.DirectoryCount:N0}개를 삭제합니다. 총 {FormatBytes(preview.TotalBytes)}입니다.",
                $"Delete {preview.FileCount:N0} file(s) and {preview.DirectoryCount:N0} folder(s) from '{node.FullPath}' on {_remoteTarget} ({FormatBytes(preview.TotalBytes)} total)."),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(new TextBlock
        {
            Text = Loc.T("미리보기 (최대 20개)", "Preview (up to 20 paths)"),
            Foreground = ThemeResources.Brush(this, "TextMuted"),
            FontSize = 11,
        });
        content.Children.Add(new TextBlock
        {
            Text = paths,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 10.5,
            MaxHeight = 180,
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(acknowledgement);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("원격 폴더 영구 삭제", "Permanently delete remote folder"),
            Content = content,
            PrimaryButtonText = Loc.T("영구 삭제", "Delete permanently"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
        };
        acknowledgement.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = true;
        acknowledgement.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = false;
        return await ShowDialogSafelyAsync(dialog) == ContentDialogResult.Primary;
    }

    private async Task<string?> PromptForNameAsync(string title, string initial, string primaryText)
    {
        var input = new TextBox { Text = initial, MinWidth = 250 };
        AutomationProperties.SetName(input, title);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = input,
            PrimaryButtonText = primaryText,
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = IsValidRemoteName(initial),
        };
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = IsValidRemoteName(input.Text);
        dialog.Opened += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        return await ShowDialogSafelyAsync(dialog) == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    private async Task<string?> PromptForRemotePathAsync(string initial)
    {
        var input = new TextBox
        {
            Text = initial,
            Header = Loc.T("이동할 전체 원격 경로", "Full remote destination path"),
            PlaceholderText = "/var/archive/name",
            MinWidth = 360,
            MaxLength = 4_096,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
        };
        var help = new TextBlock
        {
            Text = Loc.T(
                "대상 상위 폴더가 서버에 이미 있어야 하며 기존 항목을 덮어쓰지 않습니다.",
                "The destination parent must already exist; existing entries are never overwritten."),
            Foreground = ThemeResources.Brush(this, "TextMuted"),
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
        };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(input);
        content.Children.Add(help);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("다른 원격 폴더로 이동", "Move to another remote folder"),
            Content = content,
            PrimaryButtonText = Loc.T("이동", "Move"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = IsValidAbsoluteRemotePath(initial),
        };
        input.TextChanged += (_, _) =>
            dialog.IsPrimaryButtonEnabled = IsValidAbsoluteRemotePath(input.Text);
        dialog.Opened += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        return await ShowDialogSafelyAsync(dialog) == ContentDialogResult.Primary
            ? RemotePath.Normalize(input.Text)
            : null;
    }

    private async Task<ContentDialogResult> ShowDialogSafelyAsync(ContentDialog dialog)
    {
        try
        {
            return await dialog.ShowThemedAsync();
        }
        catch (Exception ex)
        {
            if (_isAvailable)
                ShowOperationError(Loc.T("대화 상자를 열 수 없습니다", "Could not open the dialog"), ex);
            return ContentDialogResult.None;
        }
    }

    private static bool IsValidRemoteName(string? name)
    {
        var value = name?.Trim();
        return !string.IsNullOrEmpty(value) && value is not "." and not ".." &&
               !value.Contains('/') && !value.Contains('\\');
    }

    private static bool IsValidSearchQuery(string? query)
    {
        var value = query?.Trim() ?? "";
        return value.Length is > 0 and <= 128 && !value.Any(char.IsControl);
    }

    private static bool IsValidAbsoluteRemotePath(string? path)
    {
        var value = path?.Trim() ?? "";
        return value.Length is > 1 and <= 4_096 && value.StartsWith('/') &&
               !value.Contains('\0') && !value.Any(char.IsControl) &&
               RemotePath.Normalize(value) != "/";
    }

    private static bool TryParseUnixMode(string? value, out int unixMode)
    {
        unixMode = 0;
        var normalized = value?.Trim() ?? "";
        if (normalized.Length is < 3 or > 4 || normalized.Any(character => character is < '0' or > '7'))
            return false;
        try
        {
            unixMode = Convert.ToInt32(normalized, 8);
            return unixMode is >= 0 and <= 0x0FFF;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private IProgress<sutty.Core.Sftp.SftpTransferProgress> CreateQueuedTransferProgress(
        SftpQueuedJob job,
        SftpTransferItemVm transfer,
        DurableProgressState state) =>
        new Progress<sutty.Core.Sftp.SftpTransferProgress>(progress =>
        {
            transfer.Report(progress);
            state.BytesTransferred = Math.Max(state.BytesTransferred, progress.BytesTransferred);
            state.TotalBytes = Math.Max(state.TotalBytes, progress.TotalBytes);

            // Persist a coarse snapshot for the global Transfer Center without turning
            // each SFTP buffer report into a synchronous disk write on the UI thread.
            var now = DateTimeOffset.UtcNow;
            if (transfer.State != SftpTransferState.Running ||
                state.LastPhase == progress.Phase && now - state.LastPersistedAtUtc < TimeSpan.FromSeconds(1))
            {
                return;
            }

            state.LastPersistedAtUtc = now;
            state.LastPhase = progress.Phase;
            UpdateQueuedTransfer(
                job,
                SftpQueueTargetState.Running,
                bytesTransferred: state.BytesTransferred,
                totalBytes: state.TotalBytes,
                phase: progress.Phase);
        });

    private bool CanExecuteFromTransferCenter(
        SftpQueuedJob job,
        SftpQueuedTarget target,
        TransferCenterAction action)
    {
        if (!DispatcherQueue.HasThreadAccess ||
            _session is not
            {
                State: SessionState.Connected,
                SftpState: SftpConnectionState.Ready,
            } currentSession || _sftp is null ||
            !ReferenceEquals(_sftp, currentSession.Sftp) ||
            string.IsNullOrWhiteSpace(_registeredTransferTargetId) ||
            !IsMatchingTarget(target, _registeredTransferTargetId) ||
            job.Mode != SftpQueueMode.Single || job.Targets.Count != 1 ||
            !string.Equals(job.Targets[0].Id, target.Id, StringComparison.Ordinal))
        {
            return false;
        }

        var transfer = Transfers.FirstOrDefault(item =>
            string.Equals(item.QueueJobId, job.Id, StringComparison.Ordinal));
        var hasWorker = _liveWorkerJobIds.Contains(job.Id);
        return action switch
        {
            TransferCenterAction.Pause => hasWorker && transfer?.CanPause == true &&
                target.State is SftpQueueTargetState.Pending or SftpQueueTargetState.Running,
            TransferCenterAction.Cancel => hasWorker
                ? transfer?.CanCancel == true &&
                    target.State is SftpQueueTargetState.Pending or SftpQueueTargetState.Running
                : target.State is SftpQueueTargetState.Pending or SftpQueueTargetState.Paused or
                    SftpQueueTargetState.Interrupted,
            TransferCenterAction.Resume => !hasWorker &&
                target.State is SftpQueueTargetState.Paused or SftpQueueTargetState.Interrupted,
            TransferCenterAction.RetryFailed => !hasWorker &&
                target.State == SftpQueueTargetState.Failed,
            _ => false,
        };
    }

    private async Task<TransferCenterExecutorResult> ExecuteFromTransferCenterAsync(
        SftpQueuedJob snapshotJob,
        SftpQueuedTarget snapshotTarget,
        TransferCenterAction action,
        CancellationToken cancellationToken)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            var completion = new TaskCompletionSource<TransferCenterExecutorResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(async () =>
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        completion.TrySetCanceled(cancellationToken);
                        return;
                    }
                    try
                    {
                        completion.TrySetResult(await ExecuteFromTransferCenterAsync(
                            snapshotJob,
                            snapshotTarget,
                            action,
                            cancellationToken));
                    }
                    catch (Exception error)
                    {
                        completion.TrySetException(error);
                    }
                }))
            {
                return TransferCenterExecutorResult.Rejected(
                    Loc.T("세션 화면에 명령을 전달할 수 없습니다.",
                        "The command could not be dispatched to the session."));
            }
            return await completion.Task.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (_sftp is not { } sftp)
            return TransferCenterExecutorResult.Rejected(Loc.T(
                "SFTP 연결이 준비되지 않았습니다.", "The SFTP connection is not ready."));

        SftpQueuedJob? job;
        try
        {
            job = _transferQueue.Get(snapshotJob.Id);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return TransferCenterExecutorResult.Rejected(error.Message);
        }

        var target = job?.Targets.FirstOrDefault(item =>
            string.Equals(item.Id, snapshotTarget.Id, StringComparison.Ordinal));
        if (job is null || target is null || !CanExecuteFromTransferCenter(job, target, action))
        {
            return TransferCenterExecutorResult.Rejected(Loc.T(
                "전송 상태가 변경되어 이 작업을 실행하지 않았습니다.",
                "The transfer changed state, so the action was not executed."));
        }

        var live = Transfers.FirstOrDefault(item =>
            string.Equals(item.QueueJobId, job.Id, StringComparison.Ordinal));
        if (action == TransferCenterAction.Pause)
        {
            live!.Pause();
            return live.State == SftpTransferState.Pausing
                ? TransferCenterExecutorResult.Success()
                : TransferCenterExecutorResult.Rejected();
        }

        if (action == TransferCenterAction.Cancel && _liveWorkerJobIds.Contains(job.Id))
        {
            live!.Cancel(userInitiated: true);
            return live.State == SftpTransferState.Cancelling
                ? TransferCenterExecutorResult.Success()
                : TransferCenterExecutorResult.Rejected();
        }

        // Cancelling a recovered editor job never executes its source. It needs the same
        // exclusive target claim, but must not request the deliberately blocked retry lease.
        var acquired = action == TransferCenterAction.Cancel
            ? _transferQueue.TryAcquireTargetLease(job.Id, target.Id, _targetLeaseOwnerToken, out var targetLease)
            : _transferQueue.TryAcquireRetryTargetLease(job.Id, target.Id, _targetLeaseOwnerToken, out targetLease);
        if (!acquired)
        {
            return TransferCenterExecutorResult.Rejected(Loc.T(
                "이 전송은 다른 실행자가 처리 중입니다.",
                "Another worker is already handling this transfer."));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var latestJob = _transferQueue.Get(job.Id);
            var latestTarget = latestJob?.Targets.FirstOrDefault(item =>
                string.Equals(item.Id, target.Id, StringComparison.Ordinal));
            if (latestJob is null || latestTarget is null ||
                !CanExecuteFromTransferCenter(latestJob, latestTarget, action))
            {
                return TransferCenterExecutorResult.Rejected(Loc.T(
                    "전송 상태가 변경되어 이 작업을 실행하지 않았습니다.",
                    "The transfer changed state, so the action was not executed."));
            }

            if (action == TransferCenterAction.Cancel)
            {
                _transferQueue.UpdateTarget(
                    latestJob.Id,
                    latestTarget.Id,
                    SftpQueueTargetState.Cancelled,
                    latestTarget.BytesTransferred,
                    latestTarget.TotalBytes);
                if (live is not null && !_liveWorkerJobIds.Contains(latestJob.Id))
                {
                    Transfers.Remove(live);
                    live.Dispose();
                }
                RefreshRestoredTransfers();
                return TransferCenterExecutorResult.Success();
            }

            if (!string.Equals(latestJob.SourcePath, latestTarget.SourcePath,
                    StringComparison.Ordinal) ||
                !string.Equals(latestJob.DestinationPath, latestTarget.DestinationPath,
                    StringComparison.Ordinal))
            {
                return TransferCenterExecutorResult.Rejected(Loc.T(
                    "저장된 단일 전송 경로가 일치하지 않습니다.",
                    "The saved single-transfer paths do not match."));
            }

            if (live is not null)
            {
                Transfers.Remove(live);
                live.Dispose();
            }
            var transfer = TryAddTransfer(
                ResolveQueuedTransferName(latestJob),
                latestJob.SourcePath,
                latestJob.DestinationPath,
                latestTarget.TotalBytes,
                latestJob.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                    ? UiSftpTransferDirection.Upload
                    : UiSftpTransferDirection.Download,
                latestJob.Id);
            if (transfer is null)
                return TransferCenterExecutorResult.Rejected();

            var sessionVersion = _sessionVersion;
            _ = ResumeSingleQueuedJobAsync(
                latestJob,
                transfer,
                sftp,
                sessionVersion,
                targetLease!);
            targetLease = null;
            return TransferCenterExecutorResult.Success();
        }
        finally
        {
            targetLease?.Dispose();
        }
    }

    private static string ResolveQueuedTransferName(SftpQueuedJob job)
    {
        var name = job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
            ? Path.GetFileName(job.SourcePath.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar))
            : RemotePath.GetName(job.SourcePath);
        return string.IsNullOrWhiteSpace(name) ? "Transfer" : name;
    }

    private sealed class FileTreeTransferCenterExecutor : ITransferCenterExecutor
    {
        private readonly FileTreePanel _owner;

        public FileTreeTransferCenterExecutor(FileTreePanel owner) => _owner = owner;

        public bool CanExecute(
            SftpQueuedJob job,
            SftpQueuedTarget target,
            TransferCenterAction action) =>
            _owner.CanExecuteFromTransferCenter(job, target, action);

        public Task<TransferCenterExecutorResult> ExecuteAsync(
            SftpQueuedJob job,
            SftpQueuedTarget target,
            TransferCenterAction action,
            CancellationToken cancellationToken) =>
            _owner.ExecuteFromTransferCenterAsync(
                job,
                target,
                action,
                cancellationToken);
    }

    private sealed class DurableProgressState
    {
        public SftpTransferPhase? LastPhase { get; set; }

        public long BytesTransferred { get; set; }

        public long TotalBytes { get; set; }

        public DateTimeOffset LastPersistedAtUtc { get; set; } = DateTimeOffset.MinValue;
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes:N0} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        < 1024 * 1024 * 1024 => $"{bytes / 1024d / 1024d:0.#} MB",
        _ => $"{bytes / 1024d / 1024d / 1024d:0.#} GB",
    };

    private static FileNode? NodeFrom(object sender) =>
        (sender as FrameworkElement)?.Tag as FileNode;

    private sealed record RemoteSearchChoice(RemoteTreeEntry Result, string Display);

    private bool IsNodeCurrent(FileNode node) =>
        _isAvailable && FileTree.IsEnabled &&
        node.SessionVersion == _sessionVersion && _sftp is not null;

    private void ShowOperationError(string action, Exception error)
        => ShowStatus($"{action}: {error.Message}");

    private void ShowStatus(string? message, bool failed = true, string? detail = null)
    {
        StatusText.Text = message ?? "";
        ToolTipService.SetToolTip(StatusText, detail);
        AutomationProperties.SetHelpText(StatusText, detail ?? "");
        StatusText.Foreground = ThemeResources.Brush(this, failed ? "StatusRed" : "TextMuted");
        StatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }
}
