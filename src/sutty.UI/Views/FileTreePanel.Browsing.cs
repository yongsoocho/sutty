using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using sutty.Setting;
using sutty.UI.Helpers;
using sutty.UI.Services;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace sutty.UI.Views;

public sealed partial class FileTreePanel
{
    private readonly FileBrowserNavigationHistory _remoteHistory = new(StringComparer.Ordinal);
    private readonly RemotePathFavoritesStore _pathFavorites = new();
    private const string LocalDragFormat = "sutty/local-browser-copy-v1";
    private const string RemoteDragFormat = "sutty/remote-browser-copy-v1";
    private BrowserDragPayload? _browserDrag;
    private sealed record BrowserDragPayload(string Token, int SessionVersion,
        IReadOnlyList<LocalFileItemViewModel> LocalItems, IReadOnlyList<FileNode> RemoteItems);

    private void ApplyRemoteBrowserView()
    {
        if (RootNodes.Count == 0) return;
        var foldersFirst = RootNodes[0].Children.OrderByDescending(node => node.IsDirectory);
        var (sort, descending) = _remoteSort;
        IOrderedEnumerable<FileNode> ordered = sort switch
        {
            FileBrowserSort.Size => descending ? foldersFirst.ThenByDescending(node => node.Entry.Size) : foldersFirst.ThenBy(node => node.Entry.Size),
            FileBrowserSort.Modified => descending ? foldersFirst.ThenByDescending(node => node.Entry.Modified) : foldersFirst.ThenBy(node => node.Entry.Modified),
            _ => descending ? foldersFirst.ThenByDescending(node => node.Name, StringComparer.OrdinalIgnoreCase) : foldersFirst.ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase),
        };
        RemoteItems.ReplaceWith(ordered.ThenBy(node => node.Name, StringComparer.Ordinal));
        UpdateTransferButtons();
    }

    private void ApplyBrowserNavigationState()
    {
        if (LocalBackButton is null || RemoteBackButton is null) return;
        LocalBackButton.IsEnabled = LocalBrowser.CanGoBack && !LocalBrowser.IsLoading;
        LocalForwardButton.IsEnabled = LocalBrowser.CanGoForward && !LocalBrowser.IsLoading;
        var ready = _isAvailable && !LoadingRing.IsActive && _sftp is not null && RootNodes.Count > 0;
        RemoteBackButton.IsEnabled = ready && _remoteHistory.CanGoBack;
        RemoteForwardButton.IsEnabled = ready && _remoteHistory.CanGoForward;
        RemoteFavoritesButton.IsEnabled = ready;
    }

    private (FileBrowserSort By, bool Descending) _localSort, _remoteSort;

    private void LocalSort_Click(object sender, RoutedEventArgs e)
    {
        _localSort = NextSort(_localSort, sender);
        UpdateColumnHeaders();
        LocalBrowser.SetViewOptions(_localSort.By, _localSort.Descending);
        ApplyLocalBrowserState();
    }

    private void RemoteSort_Click(object sender, RoutedEventArgs e)
    {
        _remoteSort = NextSort(_remoteSort, sender);
        UpdateColumnHeaders();
        ApplyRemoteBrowserView();
    }

    // A second click on the same heading turns the order around.
    private static (FileBrowserSort, bool) NextSort((FileBrowserSort By, bool Descending) now, object heading)
    {
        var by = (FileBrowserSort)int.Parse((string)((FrameworkElement)heading).Tag, System.Globalization.CultureInfo.InvariantCulture);
        return (by, by == now.By && !now.Descending);
    }

    private void UpdateColumnHeaders()
    {
        Show(_localSort, LocalNameHeader, LocalSizeHeader, LocalDateHeader);
        Show(_remoteSort, RemoteNameHeader, RemoteSizeHeader, RemoteDateHeader);

        static void Show((FileBrowserSort By, bool Descending) sort, Button name, Button size, Button date)
        {
            foreach (var (button, by, title) in new[]
                     {
                         (name, FileBrowserSort.Name, Loc.T("이름", "Name")), (size, FileBrowserSort.Size, Loc.T("크기", "Size")),
                         (date, FileBrowserSort.Modified, Loc.T("수정일", "Modified")),
                     })
            {
                var isSorted = by == sort.By;
                button.Content = isSorted ? $"{title} {(sort.Descending ? "↓" : "↑")}" : title;
                var order = sort.Descending ? Loc.T("내림차순", "descending") : Loc.T("오름차순", "ascending");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, isSorted ? $"{title}, {order}" : title);
            }
        }
    }

    // The name keeps its room in a narrow panel.
    private void LocalColumns_SizeChanged(object sender, SizeChangedEventArgs e) => FitDate(LocalDateHeader, e.NewSize.Width);
    private void RemoteColumns_SizeChanged(object sender, SizeChangedEventArgs e) => FitDate(RemoteDateHeader, e.NewSize.Width);
    private static void FitDate(UIElement heading, double width) =>
        heading.Visibility = width >= 330 ? Visibility.Visible : Visibility.Collapsed;

    private void FolderTree_Click(object sender, RoutedEventArgs e)
    {
        RemoteTreeHost.Visibility = RemoteTreeItem.IsChecked ? Visibility.Visible : Visibility.Collapsed;
        LocalTreeHost.Visibility = LocalTreeItem.IsChecked ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void LocalBack_Click(object sender, RoutedEventArgs e)
    {
        await RunLocalNavigationAsync(() => LocalBrowser.GoBackAsync());
    }

    private async void LocalForward_Click(object sender, RoutedEventArgs e)
    {
        await RunLocalNavigationAsync(() => LocalBrowser.GoForwardAsync());
    }

    private async void RemoteBack_Click(object sender, RoutedEventArgs e)
    {
        if (_remoteHistory.BackPath is { } path) await NavigateRemoteCoreAsync(path, -1);
    }

    private async void RemoteForward_Click(object sender, RoutedEventArgs e)
    {
        if (_remoteHistory.ForwardPath is { } path) await NavigateRemoteCoreAsync(path, 1);
    }

    private async void LocalOpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        var path = LocalBrowser.CurrentPath;
        if (LocalBrowser.IsLoading || string.IsNullOrEmpty(path)) return;
        try { await LocalFolderLauncher.OpenAsync(path); }
        catch (Exception error) { ShowOperationError(Loc.T("폴더를 열 수 없습니다", "Could not open folder"), error); }
    }

    private void LocalFolders_Click(object sender, RoutedEventArgs e)
    {
        var path = LocalBrowser.CurrentPath;
        if (LocalBrowser.IsLoading || string.IsNullOrEmpty(path)) return;
        try
        {
            var paths = _pathFavorites.GetLocalPaths();
            var favorite = paths.Contains(path, StringComparer.OrdinalIgnoreCase);
            var menu = new MenuFlyout();
            var open = new MenuFlyoutItem { Text = Loc.T("탐색기에서 열기", "Open in Explorer") };
            open.Click += async (_, _) =>
            {
                try { await LocalFolderLauncher.OpenAsync(path); }
                catch (Exception error) { ShowOperationError(Loc.T("폴더를 열 수 없습니다", "Could not open folder"), error); }
            };
            menu.Items.Add(open);
            var toggle = new MenuFlyoutItem { Text = favorite ? Loc.T("현재 폴더 즐겨찾기 해제", "Remove current favorite") :
                Loc.T("현재 폴더 즐겨찾기 추가", "Bookmark current folder") };
            toggle.Click += (_, _) =>
            {
                try { _pathFavorites.SetLocalFavorite(path, !favorite); }
                catch (Exception error) { ShowFavoritesError(error); }
            };
            menu.Items.Add(toggle);
            if (paths.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var folder in paths)
            {
                var item = new MenuFlyoutItem { Text = folder };
                item.Click += async (_, _) => await NavigateLocalAsync(folder);
                menu.Items.Add(item);
            }
            menu.ShowAt(LocalFoldersButton);
        }
        catch (Exception error) { ShowFavoritesError(error); }
    }

    private void RemoteFavorites_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _sftp is null) return;
        try
        {
            var identity = LegacySftpPersistenceId();
            var path = _currentPath;
            var paths = _pathFavorites.GetPaths(identity);
            var favorite = paths.Contains(path, StringComparer.Ordinal);
            var flyout = new MenuFlyout();
            var toggle = new MenuFlyoutItem
            {
                Text = favorite ? Loc.T("현재 폴더 즐겨찾기 해제", "Remove current folder from favorites") :
                    Loc.T("현재 폴더 즐겨찾기 추가", "Add current folder to favorites"),
                Icon = new SymbolIcon(favorite ? Symbol.UnFavorite : Symbol.Favorite),
            };
            toggle.Click += (_, _) =>
            {
                try { _pathFavorites.SetFavorite(identity, path, !favorite); }
                catch (Exception error) { ShowFavoritesError(error); }
            };
            flyout.Items.Add(toggle);
            if (paths.Count > 0) flyout.Items.Add(new MenuFlyoutSeparator());
            foreach (var favoritePath in paths)
            {
                var item = new MenuFlyoutItem { Text = favoritePath };
                item.Click += async (_, _) =>
                {
                    if (_session is not null && identity == LegacySftpPersistenceId())
                        await NavigateToPathAsync(favoritePath);
                };
                flyout.Items.Add(item);
            }
            flyout.ShowAt(RemoteFavoritesButton);
        }
        catch (Exception error) { ShowFavoritesError(error); }
    }

    private void ShowFavoritesError(Exception error) => ShowOperationError(
        Loc.T("즐겨찾기를 읽거나 저장할 수 없습니다. 로컬 즐겨찾기 파일과 쓰기 권한을 확인하세요",
            "Could not read or save favorites. Check the local favorites file and write permissions"), error);

    private void LocalDragItems_Starting(object sender, DragItemsStartingEventArgs e)
    {
        var items = e.Items.OfType<LocalFileItemViewModel>().ToArray();
        if (items.Length == 0 || !_isAvailable || _sftp is null || LocalBrowser.IsLoading) { e.Cancel = true; return; }
        _browserDrag = new(Guid.NewGuid().ToString("N"), _sessionVersion, items, []);
        e.Data.SetData(LocalDragFormat, _browserDrag.Token);
        e.Data.RequestedOperation = DataPackageOperation.Copy;
    }

    private void RemoteDragItems_Starting(object sender, DragItemsStartingEventArgs e)
    {
        var items = e.Items.OfType<FileNode>().Where(IsNodeCurrent).ToArray();
        if (items.Length == 0 || !_isAvailable || _sftp is null) { e.Cancel = true; return; }
        _browserDrag = new(Guid.NewGuid().ToString("N"), _sessionVersion, [], items);
        e.Data.SetData(RemoteDragFormat, _browserDrag.Token);
        e.Data.RequestedOperation = DataPackageOperation.Copy;
    }

    private void BrowserDragItems_Completed(ListViewBase sender, DragItemsCompletedEventArgs args) => _browserDrag = null;

    private async Task<BrowserDragPayload?> ReadBrowserDragAsync(DataPackageView data, string format)
    {
        var payload = _browserDrag;
        if (payload is null || payload.SessionVersion != _sessionVersion || !data.Contains(format)) return null;
        var token = await data.GetDataAsync(format);
        return token is string value && value == payload.Token && payload.SessionVersion == _sessionVersion
            ? payload : null;
    }

    /// <summary>
    /// Whether a drag from this panel's own lists can be queued now, and the session and
    /// folder it would go to. Local items upload to the current remote folder and remote
    /// items download to the current local folder. Anything else is refused, including
    /// a drag from another tab, a closed connection or an unknown folder.
    /// </summary>
    public bool TryDescribeQueueDrop(DataPackageView data, out string caption)
    {
        caption = "";
        if (!_isAvailable || _sftp is null || _session is not { } session || LoadingRing.IsActive ||
            RootNodes.Count == 0 || _browserDrag is not { } payload || payload.SessionVersion != _sessionVersion)
            return false;
        var target = $"{session.Info.Username}@{session.Info.Host}";
        if (data.Contains(LocalDragFormat) && payload.LocalItems.Count > 0)
        {
            caption = Loc.T($"{target}:{_currentPath}에 업로드", $"Upload to {target}:{_currentPath}");
            return true;
        }
        if (data.Contains(RemoteDragFormat) && payload.RemoteItems.Count > 0 && !LocalBrowser.IsLoading &&
            !string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath))
        {
            caption = Loc.T($"{target} → {LocalBrowser.CurrentPath}에 다운로드",
                $"Download from {target} to {LocalBrowser.CurrentPath}");
            return true;
        }
        return false;
    }

    /// <summary>Queues a drop described by <see cref="TryDescribeQueueDrop"/>. Sources are only copied.</summary>
    public async Task AcceptQueueDropAsync(DataPackageView data)
    {
        if (!TryDescribeQueueDrop(data, out _)) return;
        // Pin both folders at drop time, before awaiting data or a collision dialog.
        var remoteDirectory = _currentPath;
        var localDirectory = LocalBrowser.CurrentPath;
        try
        {
            if (data.Contains(LocalDragFormat))
            {
                var payload = await ReadBrowserDragAsync(data, LocalDragFormat);
                if (payload is { LocalItems.Count: > 0 })
                    await QueueLocalUploadsAsync(payload.LocalItems, remoteDirectory);
            }
            else
            {
                var payload = await ReadBrowserDragAsync(data, RemoteDragFormat);
                if (payload is { RemoteItems.Count: > 0 })
                    await QueueRemoteDownloadsAsync(payload.RemoteItems, localDirectory);
            }
        }
        catch (Exception error)
        {
            ShowOperationError(Loc.T("드롭한 항목을 전송 큐에 등록할 수 없습니다",
                "Could not queue the dropped items"), error);
        }
    }

    private void TransferQueue_DragOver(object sender, DragEventArgs e)
    {
        if (!TryDescribeQueueDrop(e.DataView, out var caption)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = caption;
        e.Handled = true;
    }

    private async void TransferQueue_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var deferral = e.GetDeferral();
        try { await AcceptQueueDropAsync(e.DataView); }
        finally { deferral.Complete(); }
    }

    private bool CanAcceptLocalUpload(DataPackageView data) => _isAvailable && !LoadingRing.IsActive && _sftp is not null &&
        RootNodes.Count > 0 && (data.Contains(StandardDataFormats.StorageItems) ||
            data.Contains(LocalDragFormat) && _browserDrag is { LocalItems.Count: > 0 } payload && payload.SessionVersion == _sessionVersion);

    private void LocalList_DragOver(object sender, DragEventArgs e)
    {
        if (!_isAvailable || _sftp is null || LocalBrowser.IsLoading || string.IsNullOrWhiteSpace(LocalBrowser.CurrentPath) ||
            !e.DataView.Contains(RemoteDragFormat) || _browserDrag is not { RemoteItems.Count: > 0 } payload ||
            payload.SessionVersion != _sessionVersion) return;
        if ((sender as FrameworkElement)?.DataContext is LocalFileItemViewModel { IsDirectory: true, IsReparsePoint: true })
        {
            e.AcceptedOperation = DataPackageOperation.None;
            e.Handled = true;
            return;
        }
        var directory = (sender as FrameworkElement)?.DataContext is LocalFileItemViewModel { IsDirectory: true, IsReparsePoint: false } item
            ? item.FullPath : LocalBrowser.CurrentPath;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = Loc.T($"{directory}에 복사", $"Copy to {directory}");
        e.Handled = true;
    }

    private async void LocalList_Drop(object sender, DragEventArgs e)
    {
        if (e.Handled || !_isAvailable || LocalBrowser.IsLoading || !e.DataView.Contains(RemoteDragFormat)) return;
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is LocalFileItemViewModel { IsDirectory: true, IsReparsePoint: true })
        {
            ShowLocalStatus(Loc.T("연결된 폴더에는 드롭할 수 없습니다. 실제 폴더를 선택하세요.",
                "Cannot drop into a linked folder. Choose a real folder."));
            return;
        }
        var deferral = e.GetDeferral();
        // Pin the folder at drop time, before awaiting data or a collision dialog.
        var directory = (sender as FrameworkElement)?.DataContext is LocalFileItemViewModel { IsDirectory: true, IsReparsePoint: false } item
            ? item.FullPath : LocalBrowser.CurrentPath;
        try
        {
            var payload = await ReadBrowserDragAsync(e.DataView, RemoteDragFormat);
            if (payload is not null) await QueueRemoteDownloadsAsync(payload.RemoteItems, directory);
        }
        catch (Exception error) { ShowOperationError(Loc.T("드롭한 파일을 내려받을 수 없습니다", "Could not download dropped files"), error); }
        finally { deferral.Complete(); }
    }
}
