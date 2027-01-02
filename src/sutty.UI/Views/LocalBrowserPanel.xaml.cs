using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using sutty.UI.Helpers;
using sutty.UI.Services;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace sutty.UI.Views;

/// <summary>One local tab's browser. Filesystem enumeration uses the existing read-only service.</summary>
public sealed partial class LocalBrowserPanel : UserControl, IDisposable
{
    private string _shellDirectory = "";
    private int _navigationVersion;
    private bool _hasDirectory;
    private bool _disposed;
    private bool _followsShell = true;
    private bool _navigating;
    private string? _navigationError;
    private CancellationTokenSource? _navigationCancellation;

    public LocalFileBrowserViewModel Browser { get; } = new(new LocalFileBrowserService());

    public LocalBrowserPanel()
    {
        InitializeComponent();
        UpdateColumnHeaders();
        UpdateState();
    }

    public event EventHandler? ConnectSshRequested;

    /// <summary>Room after the path for the side panel's close button.</summary>
    public double HeaderEndSpace
    {
        set => PathBox.Margin = new Thickness(0, 0, value, 0);
    }

    /// <summary>Names the shell on the path, and offers an SSH connection where one can be used.</summary>
    public void SetShell(string identity, string description, bool canConnectSsh)
    {
        ToolTipService.SetToolTip(PathBox, description);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(PathBox, identity);
        ConnectSshHint.Visibility = canConnectSsh ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ConnectSsh_Click(object sender, RoutedEventArgs e) =>
        ConnectSshRequested?.Invoke(this, EventArgs.Empty);

    private (FileBrowserSort By, bool Descending) _sort;

    private void LocalColumns_SizeChanged(object sender, SizeChangedEventArgs e) =>
        FileBrowserColumns.FitDate(LocalDateHeader, e.NewSize.Width);

    private void LocalSort_Click(object sender, RoutedEventArgs e)
    {
        _sort = FileBrowserColumns.NextSort(_sort, sender);
        Browser.SetViewOptions(_sort.By, _sort.Descending);
        UpdateColumnHeaders();
    }

    private void UpdateColumnHeaders() =>
        FileBrowserColumns.Show(_sort, LocalNameHeader, LocalSizeHeader, LocalDateHeader);

    public Task FollowWorkingDirectoryAsync(string directory, bool force = false)
    {
        if (_disposed) return Task.CompletedTask;
        _followsShell = true;
        FollowShellButton.Visibility = Visibility.Visible;
        if (!force && string.Equals(_shellDirectory, directory, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;
        _shellDirectory = directory ?? "";
        if (string.IsNullOrWhiteSpace(_shellDirectory))
        {
            CancelPendingNavigation();
            _hasDirectory = false;
            PathBox.Text = "";
            UpdateState();
            StatusText.Text = Loc.T("현재 셸 폴더를 확인하는 중입니다.", "Waiting for the current shell directory.");
            return Task.CompletedTask;
        }
        PathBox.Text = _shellDirectory;
        var path = _shellDirectory;
        return NavigateAsync(token => Browser.NavigateAsync(path, token), shellNavigation: true);
    }

    /// <summary>Browse this PC even when no shell can report a filesystem directory.</summary>
    public Task ShowLocalPcAsync()
    {
        if (_disposed) return Task.CompletedTask;
        _followsShell = false;
        _shellDirectory = "";
        FollowShellButton.Visibility = Visibility.Collapsed;
        // Refresh preserves manual navigation; the first visit uses the local home folder.
        return NavigateAsync(token => Browser.RefreshAsync(token));
    }

    public void CancelPendingNavigation()
    {
        ++_navigationVersion;
        _navigationCancellation?.Cancel();
        _navigationCancellation?.Dispose();
        _navigationCancellation = null;
        _navigating = false;
        LoadingRing.IsActive = false;
        UpdateState();
    }

    private async Task NavigateAsync(Func<CancellationToken, Task<bool>> action, bool shellNavigation = false)
    {
        if (_disposed) return;
        CancelPendingNavigation();
        var version = _navigationVersion;
        var cancellation = new CancellationTokenSource();
        _navigationCancellation = cancellation;
        _navigating = true;
        _navigationError = null;
        if (shellNavigation) _hasDirectory = false;
        UpdateState();
        LoadingRing.IsActive = true;
        try
        {
            var loaded = await action(cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || version != _navigationVersion) return;
            if (loaded) _hasDirectory = true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!_disposed && version == _navigationVersion)
            {
                LoadingRing.IsActive = false;
                _navigationError = error.Message;
            }
        }
        finally
        {
            if (!_disposed && version == _navigationVersion)
            {
                _navigating = false;
                _navigationCancellation = null;
                cancellation.Dispose();
                UpdateState();
            }
        }
    }

    public void RefreshLanguage()
    {
        Bindings.Update();
        UpdateColumnHeaders();
        UpdateState();
    }

    private void UpdateState()
    {
        if (_disposed) return;
        // The view-model can finish cancellation after this panel has switched tabs or
        // cleared an unknown shell directory. Only this panel's current request is loading.
        var loading = _navigating;
        FileList.Visibility = _hasDirectory ? Visibility.Visible : Visibility.Collapsed;
        FileList.IsEnabled = !loading;
        EmptyText.Visibility = _hasDirectory && !loading && Browser.Items.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
        LoadingRing.IsActive = loading;
        BackButton.IsEnabled = Browser.CanGoBack && !loading;
        ForwardButton.IsEnabled = Browser.CanGoForward && !loading;
        ParentButton.IsEnabled = _hasDirectory && Browser.CanNavigateParent && !loading;
        if (_hasDirectory && !loading) PathBox.Text = Browser.CurrentPath;
        StatusText.Text = _followsShell && !_hasDirectory && string.IsNullOrWhiteSpace(_shellDirectory)
            ? Loc.T("현재 셸 폴더를 확인하는 중입니다.", "Waiting for the current shell directory.")
            : _navigationError ?? Browser.ErrorMessage ?? "";
    }

    private async void Back_Click(object sender, RoutedEventArgs e) =>
        await NavigateAsync(token => Browser.GoBackAsync(token));
    private async void Forward_Click(object sender, RoutedEventArgs e) =>
        await NavigateAsync(token => Browser.GoForwardAsync(token));
    private async void Parent_Click(object sender, RoutedEventArgs e) =>
        await NavigateAsync(token => Browser.NavigateParentAsync(token));
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_hasDirectory) await NavigateAsync(token => Browser.RefreshAsync(token));
        else if (_followsShell) await FollowWorkingDirectoryAsync(_shellDirectory, force: true);
        else await ShowLocalPcAsync();
    }
    private async void FollowShell_Click(object sender, RoutedEventArgs e) =>
        await FollowWorkingDirectoryAsync(_shellDirectory, force: true);

    private async void PathBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        var path = PathBox.Text;
        await NavigateAsync(token => Browser.NavigateAsync(path, token));
    }

    private async void FileItem_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // The row under the pointer: icon, name or blank area. Never the selected row.
        LocalFileItemViewModel? item = null;
        for (var element = e.OriginalSource as DependencyObject;
             element is not null && !ReferenceEquals(element, FileList);
             element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
        {
            if (element is not ListViewItem container) continue;
            item = FileList.ItemFromContainer(container) as LocalFileItemViewModel;
            break;
        }
        if (_disposed || _navigating || !_hasDirectory || item is null) return;
        e.Handled = true;
        await OpenItemAsync(item);
    }
    private async void FileList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (FileList.SelectedItem is LocalFileItemViewModel item) await OpenItemAsync(item);
    }

    private async Task OpenItemAsync(LocalFileItemViewModel item)
    {
        if (_disposed || _navigating || !_hasDirectory) return;
        if (item.IsDirectory)
            await NavigateAsync(token => Browser.NavigateAsync(item.FullPath, token));
        else
        {
            try { await Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(item.FullPath)); }
            catch (Exception error) { StatusText.Text = error.Message; }
        }
    }

    private async void OpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (!_hasDirectory) return;
        try { await Launcher.LaunchFolderAsync(await StorageFolder.GetFolderFromPathAsync(Browser.CurrentPath)); }
        catch (Exception error) { StatusText.Text = error.Message; }
    }

    private void FileList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        var items = e.Items.OfType<LocalFileItemViewModel>().ToArray();
        if (items.Length == 0 || !_hasDirectory || _disposed || _navigating) { e.Cancel = true; return; }
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var storageItems = new List<IStorageItem>();
                foreach (var item in items)
                    storageItems.Add(item.IsDirectory
                        ? await StorageFolder.GetFolderFromPathAsync(item.FullPath)
                        : await StorageFile.GetFileFromPathAsync(item.FullPath));
                request.SetData(storageItems);
            }
            catch (Exception error)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_disposed) StatusText.Text = error.Message;
                });
            }
            finally { deferral.Complete(); }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingNavigation();
        Browser.Dispose();
        GC.SuppressFinalize(this);
    }
}
