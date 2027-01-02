using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Command;
using sutty.Core.Security;
using sutty.Setting;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace sutty.UI.Views;

/// <summary>
/// Displays explicit saved-host profiles separately from append-only connection history.
/// Secret values are resolved only when a saved profile is opened.
/// </summary>
public sealed partial class HostListPanel : UserControl
{
    private readonly List<HostInfoModel> _allSaved = [];
    private readonly List<HostInfoModel> _allTop = [];
    private readonly List<HostInfoModel> _allRecent = [];
    private string _currentQuery = "";
    private bool _storeUnavailable;
    private bool _deleteActionInProgress;
    private bool? _asRows;
    private Grid? _viewSwitchRow;
    public IntPtr OwnerWindowHandle { get; set; }

    public ObservableCollection<HostInfoModel> SavedHosts { get; } = [];
    public ObservableCollection<HostInfoModel> TopHosts { get; } = [];
    public ObservableCollection<HostInfoModel> FilteredHosts { get; } = [];

    public event EventHandler? NewSshRequested;
    private void NewSsh_Click(object sender, RoutedEventArgs e) => NewSshRequested?.Invoke(this, EventArgs.Empty);

    public event EventHandler<HostInfoModel>? RouteRequested;
    public event EventHandler<HostInfoModel>? EditRequested;
    public event EventHandler<HostInfoModel>? ConnectRequested;

    public HostListPanel()
    {
        InitializeComponent();
        ApplyView();
        LoadFromStore();
        ApplyFilter("");

        SavedRepeater.ElementPrepared += OnElementPrepared;
        TopRepeater.ElementPrepared += OnElementPrepared;
        HostRepeater.ElementPrepared += OnElementPrepared;
        SearchBox.GotFocus += (_, _) => KeepsKeyboard = true;
        Loaded += (_, _) => { HostProfileStore.Changed -= HostProfiles_Changed; HostProfileStore.Changed += HostProfiles_Changed; ApplyView(); RefreshFromStore(); };
        Unloaded += (_, _) => HostProfileStore.Changed -= HostProfiles_Changed;
    }

    private void HostProfiles_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshFromStore);

    private void OnElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is not Controls.HostCard card) return;

        card.IsRow = _asRows == true;
        card.ReserveTagLine = sender.ItemsSource is IEnumerable<HostInfoModel> hosts && hosts.Any(host => host.HasTags);
        card.OrganizeRequested -= OnOrganizeRequested;
        card.OrganizeRequested += OnOrganizeRequested;
        card.RouteRequested -= OnRouteRequested;
        card.RouteRequested += OnRouteRequested;
        card.EditRequested -= OnEditRequested;
        card.EditRequested += OnEditRequested;
        card.Clicked -= OnCardClicked;
        card.Clicked += OnCardClicked;
        card.PrimaryActionRequested -= OnPrimaryActionRequested;
        card.PrimaryActionRequested += OnPrimaryActionRequested;
        card.DeleteRequested -= OnDeleteRequested;
        card.DeleteRequested += OnDeleteRequested;
        card.DuplicateRequested -= OnDuplicateRequested;
        card.DuplicateRequested += OnDuplicateRequested;
        card.AuthenticationAliasRequested -= OnAuthenticationAliasRequested;
        card.AuthenticationAliasRequested += OnAuthenticationAliasRequested;
    }

    private void CardsToggle_Click(object sender, RoutedEventArgs args) => ChooseView(asRows: false);

    private void RowsToggle_Click(object sender, RoutedEventArgs args) => ChooseView(asRows: true);

    private void ChooseView(bool asRows)
    {
        if (SettingsService.Current.HostListAsRows != asRows)
        {
            SettingsService.Current.HostListAsRows = asRows;
            // A failed save still changes this window. Only the next start falls back to the old view.
            if (SettingsService.Save() is { Succeeded: false } failed)
                System.Diagnostics.Debug.WriteLine($"Host view save failed: {failed.Error?.GetType().Name}");
        }
        ApplyView();
    }

    private void ApplyView()
    {
        var asRows = SettingsService.Current.HostListAsRows;
        // A click on the chosen button turns it off, so both are always set again.
        CardsToggle.IsChecked = !asRows;
        RowsToggle.IsChecked = asRows;
        if (_asRows == asRows) return;

        _asRows = asRows;
        foreach (var repeater in new[] { TopRepeater, SavedRepeater, HostRepeater })
        {
            for (var index = 0; index < (repeater.ItemsSourceView?.Count ?? 0); index++)
                if (repeater.TryGetElement(index) is Controls.HostCard card) card.IsRow = asRows;
            repeater.Layout = asRows
                ? new StackLayout { Spacing = 6 }
                : new UniformGridLayout
                {
                    ItemsStretch = UniformGridLayoutItemsStretch.Fill,
                    MinColumnSpacing = 6,
                    MinItemWidth = 136,
                    MinRowSpacing = 6,
                };
        }
    }

    private void PlaceViewSwitch()
    {
        var header = new[] { TopHeader, SavedHeader, RecentHeader }
            .FirstOrDefault(row => row.Visibility == Visibility.Visible);
        // FrameworkElement.Parent is still null while the constructor runs, so the row is kept here.
        var current = _viewSwitchRow ?? TopHeader;
        if (header is null || header == current) return;
        current.Children.Remove(ViewSwitch);
        header.Children.Add(ViewSwitch);
        _viewSwitchRow = header;
    }

    private void OnEditRequested(object? sender, HostInfoModel host) => EditRequested?.Invoke(this, host);

    private void OnRouteRequested(object? sender, HostInfoModel host) => RouteRequested?.Invoke(this, host);

    /// <summary>
    /// False from opening a host until the search is used again. The terminal of that host may take
    /// the keyboard then, while a search that goes on meanwhile keeps it.
    /// </summary>
    internal bool KeepsKeyboard { get; private set; } = true;

    private void OnCardClicked(object? sender, HostInfoModel host)
    {
        KeepsKeyboard = false;
        ConnectRequested?.Invoke(this, host);
    }

    public void RefreshFromStore()
    {
        LoadFromStore();
        ApplyFilter(_currentQuery);
    }

    public void RefreshLanguage()
    {
        Bindings.Update();
        RefreshFromStore();
    }

    private async void OnPrimaryActionRequested(object? sender, HostInfoModel host)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(host.ProfileId))
            {
                HostProfileStore.SetFavorite(host.ProfileId, !host.IsPinned);
                RefreshFromStore();
                return;
            }
            if (!host.IsRouteKnown)
            {
                await ShowUnknownRouteAsync(host);
                return;
            }

            HostProfileStore.Save(new HostProfileDraft
            {
                LaunchKind = host.LaunchKind,
                DisplayName = host.Alias,
                Host = host.Hostname,
                Port = host.Port,
                Username = host.Username,
                AuthMethod = host.AuthMethod,
                PrivateKeyPath = host.PrivateKeyPath,
                Tags = host.Tags,
                IsFavorite = true,
                Route = host.Route,
                Tunnels = host.Tunnels,
            });
            RefreshFromStore();
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or
                                      IOException or UnauthorizedAccessException or
                                      ArgumentException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine($"Saved-host action failed: {error.GetType().Name}");
            await ShowStorageActionErrorAsync();
        }
    }

    private async void OnDeleteRequested(object? sender, HostInfoModel host)
    {
        if (_deleteActionInProgress ||
            (!host.IsHistoryEntry && (!host.IsSavedProfile || string.IsNullOrWhiteSpace(host.ProfileId)))) return;
        _deleteActionInProgress = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = host.IsHistoryEntry
                    ? Helpers.Loc.T("접속 기록 삭제", "Delete connection history entry")
                    : Helpers.Loc.T("저장 호스트 삭제", "Delete saved host"),
                Content = host.IsHistoryEntry
                    ? Helpers.Loc.T(
                        $"'{host.Alias}'의 이 접속 기록만 삭제할까요? 저장 호스트와 즐겨찾기, 다른 접속 기록은 유지됩니다.",
                        $"Delete only this connection history entry for '{host.Alias}'? Saved hosts, favorites, and other connection history will be kept.")
                    : Helpers.Loc.T(
                        $"'{host.Alias}' 저장 호스트를 삭제할까요? 접속 기록은 유지됩니다.",
                        $"Delete the saved host '{host.Alias}'? Connection history will be kept."),
                PrimaryButtonText = host.IsHistoryEntry ? Helpers.Loc.T("기록에서 지우기", "Remove from history") : Helpers.Loc.T("삭제", "Delete"),
                CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
            };
            if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary) return;

            if (host.IsHistoryEntry)
            {
                HostHistoryStore.DeleteEntry(host.HistoryEntryId!.Value);
                RefreshFromStore();
                return;
            }
            if (!HostProfileStore.Delete(host.ProfileId!)) { RefreshFromStore(); return; }

            if (!string.IsNullOrWhiteSpace(host.CredentialId))
            {
                try
                {
                    LocalCredentialVault.Default.Delete(host.CredentialId);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                              System.Security.Cryptography.CryptographicException or
                                              System.ComponentModel.Win32Exception or ArgumentException)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Encrypted credential cleanup failed: {error.GetType().Name}");
                }
            }

            RefreshFromStore();
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or
                                      IOException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Debug.WriteLine($"Saved-host delete failed: {error.GetType().Name}");
            await ShowStorageActionErrorAsync();
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // A competing dialog must not turn a failed confirmation into consent.
            System.Diagnostics.Debug.WriteLine($"Host removal dialog unavailable: {error.GetType().Name}");
        }
        finally { _deleteActionInProgress = false; }
    }

    private async void OnOrganizeRequested(object? sender, HostInfoModel host)
    {
        if (host.ProfileId is null) return;
        try
        {
            var original = HostProfileStore.GetById(host.ProfileId);
            if (original is null || original.IsExternalCommand) return;
            var name = new TextBox { Header = Helpers.Loc.T("이름", "Name"), Text = original.DisplayName, MaxLength = 128 };
            var group = new TextBox { Header = Helpers.Loc.T("그룹", "Group"), Text = original.GroupName, MaxLength = 64 };
            // WinUI truncates Text at the first newline if AcceptsReturn is still false.
            var tags = new TextBox { Header = Helpers.Loc.T("태그 (줄마다 하나, 최대 16개)", "Tags (one per line, up to 16)"),
                AcceptsReturn = true, Text = string.Join(Environment.NewLine, original.Tags), MaxHeight = 120 };
            var environments = new[] { HostEnvironments.Unclassified, HostEnvironments.Development,
                HostEnvironments.Staging, HostEnvironments.Production };
            var environment = new ComboBox { Header = Helpers.Loc.T("환경", "Environment"),
                ItemsSource = new[] { Helpers.Loc.T("미분류", "Unclassified"), Helpers.Loc.T("개발", "Development"),
                    Helpers.Loc.T("스테이징", "Staging"), Helpers.Loc.T("운영", "Production") },
                SelectedIndex = Array.IndexOf(environments, HostEnvironments.Normalize(original.Environment)) };
            var fields = new StackPanel { Spacing = 8 };
            fields.Children.Add(name);
            fields.Children.Add(group);
            fields.Children.Add(tags);
            fields.Children.Add(environment);
            var dialog = new ContentDialog { XamlRoot = XamlRoot,
                Title = Helpers.Loc.T("이름·그룹·태그 편집", "Edit name, group and tags"),
                Content = new ScrollViewer { Content = fields, MaxHeight = 440 },
                PrimaryButtonText = Helpers.Loc.T("저장", "Save"), CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Primary };
            if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary) return;
            if (!HostProfileStore.UpdateOrganization(original, name.Text, group.Text,
                    tags.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries), environments[environment.SelectedIndex]))
                await ShowStorageActionErrorAsync();
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or
            ArgumentException or UnauthorizedAccessException)
        {
            await ShowStorageActionErrorAsync();
        }
    }

    private async void OnDuplicateRequested(object? sender, HostInfoModel host)
    {
        if (!host.IsSavedProfile || string.IsNullOrWhiteSpace(host.ProfileId)) return;
        var name = new TextBox { Header = Helpers.Loc.T("새 호스트 이름", "New host name"), MaxLength = 128,
            Text = $"{host.Alias[..Math.Min(host.Alias.Length, 120)]} (copy)" };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(name);
        content.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Helpers.Loc.T(
            "연결 설정과 로컬 키 경로를 복제합니다. 저장된 비밀번호 연결은 복제하지 않습니다.",
            "Copies connection settings and local key paths. Saved password bindings are not copied.") });
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = Helpers.Loc.T("호스트 복제", "Duplicate host"), Content = content,
            PrimaryButtonText = Helpers.Loc.T("복제", "Duplicate"), CloseButtonText = Helpers.Loc.T("취소", "Cancel"), DefaultButton = ContentDialogButton.Close };
        if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary) return;
        try { HostProfileStore.Duplicate(host.ProfileId, name.Text); RefreshFromStore(); }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { await ShowStorageActionErrorAsync(); }
    }

    private async void OnAuthenticationAliasRequested(object? sender, HostInfoModel host)
    {
        if (!host.IsSavedProfile || host.IsExternalCommand || string.IsNullOrWhiteSpace(host.ProfileId)) return;
        try
        {
            var profile = HostProfileStore.GetById(host.ProfileId);
            if (profile is null) return;
            var alias = new TextBox { Header = Helpers.Loc.T("인증 별칭 (예: team-dev)", "Authentication alias (e.g. team-dev)"),
                Text = profile.AuthenticationAlias, MaxLength = 64 };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(alias);
            content.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Helpers.Loc.T(
                "공유할 논리적 이름입니다. 팀원은 가져온 호스트를 열어 이 이름에 맞는 자신의 키·계정을 설정합니다. 별칭은 비밀번호나 다른 PC의 자격증명 ID가 아닙니다.",
                "A logical name to share. Team members open the imported host and configure their own key/account for this name. The alias is not a password or another PC's credential ID.") });
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = Helpers.Loc.T("호스트 인증 별칭", "Host authentication alias"), Content = content,
                PrimaryButtonText = Helpers.Loc.T("저장", "Save"), CloseButtonText = Helpers.Loc.T("취소", "Cancel"), DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary) return;
            HostProfileStore.SetAuthenticationAlias(profile.Id, alias.Text);
            RefreshFromStore();
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { await ShowStorageActionErrorAsync(); }
    }

    /// <summary>For a history entry that does not tell which route it used. Never guess a direct one.</summary>
    internal async Task ShowUnknownRouteAsync(HostInfoModel host) => await new ContentDialog
    {
        XamlRoot = XamlRoot,
        Title = Helpers.Loc.T("접속 경로 확인", "Check the connection route"),
        Content = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"{host.Username}@{host.Hostname}:{host.Port}\n\n" + Helpers.Loc.T(
                "이 기록만으로는 어느 저장 호스트나 경유 서버로 접속했는지 알 수 없습니다. 저장된 호스트에서 선택하거나 Home에서 경로를 입력해 연결하세요.",
                "This entry does not tell which saved host or jump server was used. Choose the saved host, or enter the route in Home."),
        },
        CloseButtonText = Helpers.Loc.T("닫기", "Close"),
    }.ShowThemedInTurnAsync(() => XamlRoot is not null, default);

    private async Task ShowStorageActionErrorAsync()
    {
        var dialog = new ContentDialog
        {
            Title = Helpers.Loc.T("호스트 저장소 오류", "Host storage error"),
            Content = Helpers.Loc.T(
                "호스트 또는 접속 기록 변경을 완료하지 못했습니다. 저장소 접근 권한과 디스크 상태를 확인하세요.",
                "The host or connection history change could not be completed. Check storage permissions and disk health."),
            CloseButtonText = Helpers.Loc.T("확인", "OK"),
            XamlRoot = XamlRoot,
        };
        await dialog.ShowThemedAsync();
    }

    private void LoadFromStore()
    {
        _allSaved.Clear();
        _allTop.Clear();
        _allRecent.Clear();
        _storeUnavailable = false;

        try
        {
            HostProfileStore.EnsureInitialized();
            HostHistoryStore.Purge(SettingsService.Current.HistoryRetentionDays);

            var profiles = HostProfileStore.GetAll(limit: 1_000);

            foreach (var profile in profiles.Where(profile => profile.IsFavorite))
                _allTop.Add(FromProfile(profile));

            foreach (var profile in profiles.Where(profile => !profile.IsFavorite))
                _allSaved.Add(FromProfile(profile));

            foreach (var entry in HostHistoryStore.GetRecent(150))
                _allRecent.Add(FromHistory(entry, profiles));
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or
                                      IOException or UnauthorizedAccessException)
        {
            _storeUnavailable = true;
            System.Diagnostics.Debug.WriteLine($"Host storage load failed: {error.GetType().Name}");
        }
    }

    private static HostInfoModel FromProfile(HostProfile profile) => new()
    {
        LaunchKind = profile.LaunchKind,
        LaunchCommand = profile.LaunchCommand,
        ProfileId = profile.Id,
        IsSavedProfile = true,
        CredentialId = profile.CredentialId,
        Alias = profile.DisplayName,
        Hostname = profile.IsExternalCommand ? profile.LaunchCommand : profile.Host,
        LastConnected = profile.LastConnectedAtUtc?.LocalDateTime,
        IsPinned = profile.IsFavorite,
        Username = profile.Username,
        Port = profile.Port,
        AuthMethod = profile.AuthMethod,
        PrivateKeyPath = profile.PrivateKeyPath,
        Tags = [.. profile.Tags],
        GroupName = profile.GroupName,
        Environment = profile.Environment,
        Route = profile.Route,
        Tunnels = [.. profile.Tunnels],
    };

    private static HostInfoModel FromHistory(HostHistoryEntry entry, IReadOnlyList<HostProfile> profiles)
    {
        var (profile, routeKnown) = entry.FindProfile(profiles);
        return new()
        {
            Id = entry.Id,
            HistoryEntryId = entry.Id,
            LaunchKind = entry.IsTelnet ? HostProfileStore.TelnetKind : "SuttySsh",
            ProfileId = profile?.Id,
            CredentialId = profile?.CredentialId,
            Alias = entry.Alias,
            Hostname = entry.Hostname,
            LastConnected = entry.ConnectedAt,
            ConnectionCount = entry.ConnectionCount,
            IsPinned = profile?.IsFavorite == true,
            Username = entry.Username,
            Port = entry.Port,
            AuthMethod = entry.AuthMethod,
            PrivateKeyPath = entry.PrivateKeyPath,
            Tags = [.. entry.Tags],
            GroupName = profile?.GroupName ?? "",
            Environment = profile?.Environment ?? HostEnvironments.Unclassified,
            Outcome = entry.Outcome,
            ErrorCode = entry.ErrorCode,
            Route = profile?.Route ?? new HostRouteProfile(),
            Tunnels = profile is null ? [] : [.. profile.Tunnels],
            IsRouteKnown = routeKnown,
        };
    }

    private Func<bool>? _focusRequest;

    internal void CancelSearchFocus()
    {
        SearchBox.Loaded -= SearchBox_Ready;
        _focusRequest = null;
    }

    internal void FocusSearch(Func<bool> stillCurrent)
    {
        CancelSearchFocus();
        if (!stillCurrent()) return;
        // WinUI can arrange the search box before it dispatches Loaded.
        if (SearchBox.IsLoaded || SearchBox is { XamlRoot: not null, ActualWidth: > 0 })
        {
            SearchBox.Focus(FocusState.Keyboard);
            return;
        }
        _focusRequest = stillCurrent;
        SearchBox.Loaded += SearchBox_Ready;
    }

    private void SearchBox_Ready(object sender, RoutedEventArgs args)
    {
        var request = _focusRequest;
        CancelSearchFocus();
        if (request?.Invoke() == true) SearchBox.Focus(FocusState.Keyboard);
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        KeepsKeyboard = true;
        ApplyFilter(sender.Text);
    }

    // Enter opens the host that the search found. With several left, guessing could reach the wrong server.
    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.QueryText)) return;
        ApplyFilter(args.QueryText);
        var saved = TopHosts.Concat(SavedHosts).Take(2).ToArray();
        var found = saved.Length > 0 ? saved : FilteredHosts
            .DistinctBy(host => (host.Hostname.ToLowerInvariant(), host.Port, host.Username)).Take(2).ToArray();
        if (found.Length == 1) OnCardClicked(sender, found[0]);
    }

    private void ApplyFilter(string query)
    {
        _currentQuery = query;
        var normalizedQuery = query.Trim();

        static bool Matches(HostInfoModel host, string value) =>
            host.Alias.Contains(value, StringComparison.OrdinalIgnoreCase) ||
            host.Hostname.Contains(value, StringComparison.OrdinalIgnoreCase) ||
            host.Username.Contains(value, StringComparison.OrdinalIgnoreCase) ||
            host.GroupName.Contains(value, StringComparison.OrdinalIgnoreCase) ||
            host.Environment.Contains(value, StringComparison.OrdinalIgnoreCase) ||
            host.Tags.Any(tag => tag.Contains(value, StringComparison.OrdinalIgnoreCase));

        ReplaceWithMatches(SavedHosts, _allSaved, normalizedQuery, Matches);
        ReplaceWithMatches(TopHosts, _allTop, normalizedQuery, Matches);
        ReplaceWithMatches(FilteredHosts, _allRecent, normalizedQuery, Matches);

        SavedHeader.Visibility = SavedHosts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TopHeader.Visibility = TopHosts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentHeader.Visibility = FilteredHosts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaceViewSwitch();
        StoreErrorState.Visibility = _storeUnavailable ? Visibility.Visible : Visibility.Collapsed;
        var empty = !_storeUnavailable && SavedHosts.Count == 0 && TopHosts.Count == 0 && FilteredHosts.Count == 0;
        EmptyState.Text = Helpers.Loc.T("검색 결과가 없습니다", "No matching hosts");
        EmptyState.Visibility = empty && normalizedQuery.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FirstHost.Visibility = empty && normalizedQuery.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void ReplaceWithMatches(
        ObservableCollection<HostInfoModel> target,
        IEnumerable<HostInfoModel> source,
        string query,
        Func<HostInfoModel, string, bool> matches)
    {
        target.Clear();
        foreach (var host in source.Where(host => query.Length == 0 || matches(host, query)))
            target.Add(host);
    }
}
