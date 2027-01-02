using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using sutty.Command;
using sutty.Setting;
using sutty.UI.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace sutty.UI.Views
{
    [Flags]
    public enum SettingChangeKind
    {
        None = 0,
        Language = 1 << 0,
        Theme = 1 << 1,
        TerminalAppearance = 1 << 2,
        TerminalMode = 1 << 3,
        ConnectionPort = 1 << 4,
        ConnectionKeepAlive = 1 << 5,
        Connection = ConnectionPort | ConnectionKeepAlive,
        History = 1 << 6,
        Window = 1 << 7,
        TerminalFeatures = 1 << 8,
        Sftp = 1 << 9,
        HostProfiles = 1 << 10,
        Workspace = 1 << 11,
        Database = 1 << 12,
        Chats = 1 << 13,
        All = Language | Theme | TerminalAppearance | TerminalMode | TerminalFeatures |
              Connection | History | Window | Sftp | HostProfiles | Workspace,
    }

    public sealed class SettingsChangedEventArgs : EventArgs
    {
        public SettingsChangedEventArgs(SettingChangeKind changes)
        {
            Changes = changes;
        }

        public SettingChangeKind Changes { get; }
    }

    /// <summary>
    /// Settings editor. Discrete selections are committed immediately; free-form and
    /// numeric edits are committed after a short debounce to avoid writing once per key.
    /// </summary>
    public sealed partial class SettingsPanel : UserControl
    {
        private IntPtr _ownerWindowHandle;

        public IntPtr OwnerWindowHandle
        {
            get => _ownerWindowHandle;
            set
            {
                _ownerWindowHandle = value;
                SupportBundlePanel.OwnerWindowHandle = value;
            }
        }

        public Func<IReadOnlyList<SupportBundleTarget>>? SupportBundleTargetsProvider
        {
            get => SupportBundlePanel.TargetsProvider;
            set => SupportBundlePanel.TargetsProvider = value;
        }
        /// <summary>Raised after settings have been written. Kept for existing consumers.</summary>
        public event EventHandler? Saved;

        /// <summary>Raised with the affected setting groups after an automatic or manual save.</summary>
        public event EventHandler<SettingsChangedEventArgs>? SettingsChanged;

        /// <summary>Raised when the selected theme changes.</summary>
        public event EventHandler<string>? ThemeChanged;

        private readonly DispatcherQueueTimer _saveTimer;
        private bool _loading = true;
        private SettingChangeKind _pendingChanges;
        private IReadOnlyList<string> _installedFonts = [];
        private bool _resetInProgress;

        public SettingsPanel()
        {
            InitializeComponent();

            _saveTimer = DispatcherQueue.CreateTimer();
            _saveTimer.Interval = TimeSpan.FromMilliseconds(250);
            _saveTimer.IsRepeating = false;
            _saveTimer.Tick += (_, _) => CommitPendingChanges();

            var settings = SettingsService.Current;
            RequestedTheme = ThemeManager.IsDark(settings.Theme)
                ? ElementTheme.Dark
                : ElementTheme.Light;

            LoadSettingsControls(settings);

            ReleaseVersionText.Text = AppReleaseInfo.DisplayVersion;
            ReleaseBuildText.Text = string.IsNullOrWhiteSpace(AppReleaseInfo.BuildMetadata)
                ? Loc.T("로컬 빌드", "Local build")
                : $"Build {AppReleaseInfo.BuildMetadata}";

            SettingsNav.SelectedItem = SettingsNav.MenuItems.First();
            _loading = false;
            _ = LoadInstalledFontsAsync();
        }

        private void LoadSettingsControls(AppSettings settings)
        {
            var wasLoading = _loading;
            _loading = true;
            try
            {
                RequestedTheme = ThemeManager.IsDark(settings.Theme)
                    ? ElementTheme.Dark : ElementTheme.Light;
                SyncThemeControls(ThemeManager.Find(settings.Theme));
                UpdateThemePreview(settings.Theme);
                LanguageCombo.SelectedIndex = settings.Language == "en" ? 1 : 0;

                FontSizeBox.Value = settings.TerminalFontSize;
                PopulateTerminalAppearanceChoices(settings);
                ScrollbackBox.Value = settings.TerminalScrollbackLines;
                CursorBlinkToggle.IsOn = settings.TerminalCursorBlink;
                ConfirmLongPasteToggle.IsOn = settings.TerminalConfirmLongPaste;
                LongPasteLinesBox.Value = settings.TerminalLongPasteLines;
                LongPasteCharactersBox.Value = settings.TerminalLongPasteCharacters;
                LongPasteLinesBox.IsEnabled = settings.TerminalConfirmLongPaste;
                LongPasteCharactersBox.IsEnabled = settings.TerminalConfirmLongPaste;
                ContrastCorrectionToggle.IsOn = settings.TerminalContrastCorrection;
                BackspaceControlHToggle.IsOn = settings.TerminalBackspaceSendsControlH;
                HomeEndTildeToggle.IsOn = settings.TerminalHomeEndSendsTilde;
                InlineSuggestionsToggle.IsOn = settings.TerminalInlineSuggestions;
                ShowPaneShortcuts(settings);
                ScreenReaderToggle.IsOn = settings.TerminalScreenReaderMode;
                LoadShellProfileToggle.IsOn = settings.LoadLocalShellProfile;
                AutoCloseDisconnectedTabsToggle.IsOn = settings.AutoCloseDisconnectedTabs;
                CloseApplicationWithLastSessionToggle.IsOn = settings.CloseApplicationWithLastSession;
                StructuredHighlightToggle.IsOn = settings.EnableStructuredTextHighlighting;
                SeverityHighlightToggle.IsOn = settings.EnableSeverityHighlighting;
                CommandSuggestionToggle.IsOn = settings.EnableCommandSuggestions;
                SuggestionTabToggle.IsOn = settings.AcceptSuggestionWithTab;
                DefaultPortBox.Value = settings.DefaultSshPort;
                KeepAliveBox.Value = settings.DefaultKeepAliveSeconds;
                SftpRetryToggle.IsOn = settings.SftpRetryEnabled;
                EditorExecutableBox.Text = settings.ExternalEditorExecutable;
                EditorArgumentsBox.Text = settings.ExternalEditorArguments;
                SftpRetryCountBox.Value = settings.SftpRetryCount;
                SftpWorkersBox.Value = settings.SftpTransferWorkers;
                SftpRetryCountBox.IsEnabled = settings.SftpRetryEnabled;
                SftpVerificationCombo.SelectedItem = SftpVerificationCombo.Items
                    .OfType<ComboBoxItem>()
                    .FirstOrDefault(item => string.Equals(
                        item.Tag as string,
                        settings.SftpVerificationMode,
                        StringComparison.OrdinalIgnoreCase))
                    ?? SftpVerificationCombo.Items[1];
                SftpConflictPolicyCombo.SelectedItem = SftpConflictPolicyCombo.Items
                    .OfType<ComboBoxItem>()
                    .FirstOrDefault(item => string.Equals(
                        item.Tag as string,
                        settings.SftpConflictPolicy,
                        StringComparison.OrdinalIgnoreCase))
                    ?? SftpConflictPolicyCombo.Items[0];
                HistoryDaysBox.Value = settings.HistoryRetentionDays;
                RestoreWorkspaceToggle.IsOn = settings.RestoreWorkspaceOnStartup;
                ConfirmWorkspaceRestoreToggle.IsOn = settings.ConfirmWorkspaceRestore;
                ConfirmWorkspaceRestoreToggle.IsEnabled = settings.RestoreWorkspaceOnStartup;

                MainWidthBox.Value = PositiveOrNaN(settings.MainWindowWidth);
                MainHeightBox.Value = PositiveOrNaN(settings.MainWindowHeight);
                PanelWidthBox.Value = settings.RightPanelWidth > 0 ? settings.RightPanelWidth : 400;
            }
            finally
            {
                _loading = wasLoading;
            }
        }

        private static double PositiveOrNaN(int value) => value > 0 ? value : double.NaN;

        private void PopulateTerminalAppearanceChoices(AppSettings settings)
        {
            PopulateFontChoices(settings);

            TerminalThemeCombo.Items.Clear();
            TerminalThemeCombo.Items.Add(new ComboBoxItem
            {
                Content = Loc.T("앱 테마에 맞춤", "Follow application theme"),
                Tag = TerminalThemeCatalog.FollowApplication,
            });
            foreach (var preset in TerminalThemeCatalog.Presets)
            {
                TerminalThemeCombo.Items.Add(new ComboBoxItem
                {
                    Content = preset.DisplayName,
                    Tag = preset.Id,
                });
            }

            TerminalThemeCombo.SelectedItem = TerminalThemeCombo.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Tag as string,
                    settings.TerminalTheme,
                    StringComparison.OrdinalIgnoreCase))
                ?? TerminalThemeCombo.Items[0];

            CursorStyleCombo.Items.Clear();
            AddCursorChoice("bar", Loc.T("얇은 세로선", "Thin bar"));
            AddCursorChoice("underline", Loc.T("밑줄 — 글자를 가리지 않음", "Underline — does not cover text"));
            AddCursorChoice("block", Loc.T("블록", "Block"));
            CursorStyleCombo.SelectedItem = CursorStyleCombo.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Tag as string,
                    settings.TerminalCursorStyle,
                    StringComparison.OrdinalIgnoreCase))
                ?? CursorStyleCombo.Items[0];

            TerminalEncodingCombo.Items.Clear();
            foreach (var name in sutty.Core.Terminal.TerminalTextEncoding.Names)
                TerminalEncodingCombo.Items.Add(new ComboBoxItem { Content = name, Tag = name });
            TerminalEncodingCombo.SelectedItem = TerminalEncodingCombo.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Tag as string,
                    settings.TerminalEncoding,
                    StringComparison.OrdinalIgnoreCase))
                ?? TerminalEncodingCombo.Items[0];
        }

        private void AddCursorChoice(string id, string displayName) =>
            CursorStyleCombo.Items.Add(new ComboBoxItem { Content = displayName, Tag = id });

        private void SettingsNav_SelectionChanged(
            NavigationView sender,
            NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItem is not NavigationViewItem item)
                return;

            ShowSection(item.Tag as string);
        }

        private void SettingsNav_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
        {
            sender.IsPaneOpen = args.DisplayMode == NavigationViewDisplayMode.Expanded;
            FitSettingsContent();
        }

        private void SettingsNav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            // Invoking the current section does not raise SelectionChanged.
            CloseSettingsOverlay();
        }

        private void CloseSettingsOverlay()
        {
            if (SettingsNav.DisplayMode != NavigationViewDisplayMode.Expanded)
                SettingsNav.IsPaneOpen = false;
        }

        private void SettingsContentGrid_SizeChanged(object sender, SizeChangedEventArgs e) => FitSettingsContent();

        private void FitSettingsContent()
        {
            if (SettingsContentGrid is null) return;
            var inset = SettingsContentGrid.ActualWidth < 480 ? 12 : 20;
            // In a narrow window the menu button lies over the page instead of beside it.
            var top = SettingsNav.DisplayMode == NavigationViewDisplayMode.Minimal ? 48 : 12;
            var padding = new Thickness(inset, top, inset, 24);
            if (SettingsContentGrid.Padding != padding)
                SettingsContentGrid.Padding = padding;
        }

        private void TerminalFields_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Both cards have the same inner width. A narrow card puts the second group below the first.
            PlaceFields(FontFields, ThemeFields, e.NewSize.Width < 650);
            PlaceFields(ShortcutHelp, ShortcutFields, e.NewSize.Width < 930);

            static void PlaceFields(FrameworkElement first, FrameworkElement second, bool stacked)
            {
                Grid.SetColumnSpan(first, stacked ? 2 : 1);
                Grid.SetRow(second, stacked ? 1 : 0);
                Grid.SetColumn(second, stacked ? 0 : 1);
                Grid.SetColumnSpan(second, stacked ? 2 : 1);
                second.Margin = new Thickness(0, stacked ? 10 : 0, 0, 0);
            }
        }

        public void NavigateToSection(string section)
        {
            var tag = string.Equals(section, "Support", StringComparison.Ordinal)
                ? "Troubleshooting"
                : section;
            var item = SettingsNav.MenuItems
                .OfType<NavigationViewItem>()
                .FirstOrDefault(candidate => string.Equals(candidate.Tag as string, tag, StringComparison.Ordinal));
            if (item is null)
                return;
            if (ReferenceEquals(SettingsNav.SelectedItem, item))
                ShowSection(tag);
            else
                SettingsNav.SelectedItem = item;
        }

        private void ShowSection(string? tag)
        {
            AppearancePane.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
            TerminalPane.Visibility = tag == "Terminal" ? Visibility.Visible : Visibility.Collapsed;
            ConnectionPane.Visibility = tag == "Connection" ? Visibility.Visible : Visibility.Collapsed;
            SecurityPane.Visibility = tag == "Security" ? Visibility.Visible : Visibility.Collapsed;
            SupportPane.Visibility = tag == "Troubleshooting" ? Visibility.Visible : Visibility.Collapsed;
            WindowPane.Visibility = tag == "Window" ? Visibility.Visible : Visibility.Collapsed;
            AboutPane.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;
            CloseSettingsOverlay();

            SettingsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
            if (tag == "Security") KnownHostsPanel.RefreshFromStore();
            if (tag == "About") _ = RefreshDatabaseUsageAsync();

            if (tag == "Troubleshooting")
            {
                ConnectionLogsPanel.RefreshLanguage();
                SupportBundlePanel.RefreshTargets();
            }
        }

        private void ThemeRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || ThemeRadios.SelectedItem is not string themeName)
                return;

            ApplyThemeChoice(themeName);
        }

        private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;

            SettingsService.Current.Language = LanguageCombo.SelectedIndex == 1 ? "en" : "ko";
            _loading = true;
            PopulateTerminalAppearanceChoices(SettingsService.Current);
            _loading = false;
            CommitChangesNow(SettingChangeKind.Language);
        }

        private void RefreshLanguage()
        {
            // The closed ComboBox caches the old string even after its items are localized.
            var wasLoading = _loading;
            _loading = true;
            try
            {
                Bindings.Update();
                foreach (var combo in new[] { SftpVerificationCombo, SftpConflictPolicyCombo })
                {
                    var selection = combo.SelectedIndex;
                    combo.SelectedIndex = -1;
                    combo.SelectedIndex = selection;
                }
            }
            finally { _loading = wasLoading; }
            KnownHostsPanel.RefreshLanguage();
            ConnectionLogsPanel.RefreshLanguage();
            SupportBundlePanel.RefreshLanguage();
        }

        private void DarkModeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            ApplyThemeChoice(DarkModeToggle.IsOn ? "Dark" : "Light");
        }

        private void SyncThemeControls(ThemePreset preset)
        {
            DarkModeToggle.IsOn = preset.IsDark;
            ThemeRadios.ItemsSource = ThemeManager.Presets
                .Where(p => p.IsDark == preset.IsDark)
                .Select(p => p.Name)
                .OrderByDescending(name => name is "Dark" or "Light")
                .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            ThemeRadios.SelectedItem = preset.Name;
        }

        private void ApplyThemeChoice(string themeName)
        {
            var preset = ThemeManager.Find(themeName);

            if (!Equals(ThemeRadios.SelectedItem, preset.Name))
            {
                _loading = true;
                SyncThemeControls(preset);
                _loading = false;
            }

            SettingsService.Current.Theme = preset.Name;
            RequestedTheme = preset.IsDark ? ElementTheme.Dark : ElementTheme.Light;
            UpdateThemePreview(preset.Name);
            CommitChangesNow(SettingChangeKind.Theme);
        }

        private void UpdateThemePreview(string themeName)
        {
            var theme = ThemeCatalog.FindApplication(themeName);
            AppAnsiPreview.Children.Clear();
            AppAnsiPreview.ColumnDefinitions.Clear();
            for (var index = 0; index < theme.AnsiColors.Count; index++)
            {
                AppAnsiPreview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var swatch = new Border { Background = PreviewBrush(theme.AnsiColors[index]), CornerRadius = new CornerRadius(2) };
                ToolTipService.SetToolTip(swatch, $"ANSI {index}: {theme.AnsiColors[index]}");
                Grid.SetColumn(swatch, index);
                AppAnsiPreview.Children.Add(swatch);
            }
            ThemePreviewOutput.Foreground = PreviewBrush(theme.AnsiColors[4]);
        }

        private static SolidColorBrush PreviewBrush(string hex) => new(Windows.UI.Color.FromArgb(255,
            Convert.ToByte(hex.Substring(1, 2), 16),
            Convert.ToByte(hex.Substring(3, 2), 16),
            Convert.ToByte(hex.Substring(5, 2), 16)));

        private void TerminalAppearanceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;

            var settings = SettingsService.Current;
            if (TerminalThemeCombo.SelectedItem is ComboBoxItem themeItem &&
                themeItem.Tag is string terminalTheme)
            {
                settings.TerminalTheme = terminalTheme;
            }

            if (CursorStyleCombo.SelectedItem is ComboBoxItem cursorItem &&
                cursorItem.Tag is string cursorStyle)
            {
                settings.TerminalCursorStyle = cursorStyle;
            }

            CommitChangesNow(SettingChangeKind.TerminalAppearance);
        }

        // R16: only what a new SSH or Telnet session starts with. Open sessions keep their own.
        private void TerminalEncodingCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;

            if (TerminalEncodingCombo.SelectedItem is ComboBoxItem { Tag: string name })
                SettingsService.Current.TerminalEncoding = name;
            CommitChangesNow(SettingChangeKind.TerminalAppearance);
        }

        private void TerminalAppearanceToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            SettingsService.Current.TerminalCursorBlink = CursorBlinkToggle.IsOn;
            SettingsService.Current.TerminalContrastCorrection = ContrastCorrectionToggle.IsOn;
            SettingsService.Current.TerminalBackspaceSendsControlH = BackspaceControlHToggle.IsOn;
            SettingsService.Current.TerminalHomeEndSendsTilde = HomeEndTildeToggle.IsOn;
            SettingsService.Current.TerminalInlineSuggestions = InlineSuggestionsToggle.IsOn;
            SettingsService.Current.TerminalScreenReaderMode = ScreenReaderToggle.IsOn;
            SettingsService.Current.LoadLocalShellProfile = LoadShellProfileToggle.IsOn;
            CommitChangesNow(SettingChangeKind.TerminalAppearance);
        }

        private void TerminalFeatureToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            var settings = SettingsService.Current;
            settings.EnableStructuredTextHighlighting = StructuredHighlightToggle.IsOn;
            settings.EnableSeverityHighlighting = SeverityHighlightToggle.IsOn;
            settings.EnableCommandSuggestions = CommandSuggestionToggle.IsOn;
            settings.AcceptSuggestionWithTab = SuggestionTabToggle.IsOn;
            settings.TerminalConfirmLongPaste = ConfirmLongPasteToggle.IsOn;
            LongPasteLinesBox.IsEnabled = settings.TerminalConfirmLongPaste;
            LongPasteCharactersBox.IsEnabled = settings.TerminalConfirmLongPaste;
            CommitChangesNow(SettingChangeKind.TerminalFeatures);
        }

        private void AutoCloseDisconnectedTabsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            SettingsService.Current.AutoCloseDisconnectedTabs = AutoCloseDisconnectedTabsToggle.IsOn;
            CommitChangesNow(SettingChangeKind.Workspace);
        }

        private void CloseApplicationWithLastSessionToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            SettingsService.Current.CloseApplicationWithLastSession = CloseApplicationWithLastSessionToggle.IsOn;
            CommitChangesNow(SettingChangeKind.Workspace);
        }

        private void SftpRetryToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            SettingsService.Current.SftpRetryEnabled = SftpRetryToggle.IsOn;
            SftpRetryCountBox.IsEnabled = SftpRetryToggle.IsOn;
            CommitChangesNow(SettingChangeKind.Sftp);
        }

        private void WorkspaceToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            var settings = SettingsService.Current;
            settings.RestoreWorkspaceOnStartup = RestoreWorkspaceToggle.IsOn;
            settings.ConfirmWorkspaceRestore = ConfirmWorkspaceRestoreToggle.IsOn;
            ConfirmWorkspaceRestoreToggle.IsEnabled = RestoreWorkspaceToggle.IsOn;
            CommitChangesNow(SettingChangeKind.Workspace);
        }

        private void SftpVerificationCombo_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (_loading || SftpVerificationCombo.SelectedItem is not ComboBoxItem item ||
                item.Tag is not string mode)
            {
                return;
            }

            SettingsService.Current.SftpVerificationMode = mode;
            CommitChangesNow(SettingChangeKind.Sftp);
        }

        private void SftpConflictPolicyCombo_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (_loading || SftpConflictPolicyCombo.SelectedItem is not ComboBoxItem item ||
                item.Tag is not string policy)
            {
                return;
            }

            SettingsService.Current.SftpConflictPolicy = policy;
            CommitChangesNow(SettingChangeKind.Sftp);
        }

        private async void ShareHostDefinitions_Click(object sender, RoutedEventArgs e) =>
            await SharedDefinitionsDialog.ShowAsync(XamlRoot, OwnerWindowHandle);

        private async void ImportOpenSsh_Click(object sender, RoutedEventArgs e)
        {
            if (OwnerWindowHandle == IntPtr.Zero)
            {
                ShowImportStatus("파일 선택 창을 열 수 없습니다.", "The file picker is unavailable.", false);
                return;
            }
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".config");
                picker.FileTypeFilter.Add(".txt");
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
                var file = await picker.PickSingleFileAsync();
                if (file is null || string.IsNullOrWhiteSpace(file.Path)) return;
                await ImportProfilesAsync(HostProfileImportService.ImportOpenSshFile(file.Path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                                              System.Runtime.InteropServices.COMException)
            {
                ShowImportStatus(
                    $"OpenSSH 가져오기 실패: {error.Message}",
                    $"OpenSSH import failed: {error.Message}",
                    false);
            }
        }

        private async void ImportWindowsSessions_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await ImportProfilesAsync(HostProfileImportService.ImportPuttyRegistry());
            }
            catch (Exception error) when (error is UnauthorizedAccessException or
                                              System.Security.SecurityException or IOException)
            {
                ShowImportStatus(
                    $"Windows 저장 세션 가져오기 실패: {error.Message}",
                    $"Windows saved-session import failed: {error.Message}",
                    false);
            }
        }

        private async void ImportIniProfiles_Click(object sender, RoutedEventArgs e)
        {
            if (OwnerWindowHandle == IntPtr.Zero)
            {
                ShowImportStatus("폴더 선택 창을 열 수 없습니다.", "The folder picker is unavailable.", false);
                return;
            }
            try
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
                var folder = await picker.PickSingleFolderAsync();
                if (folder is null || string.IsNullOrWhiteSpace(folder.Path)) return;
                await ImportProfilesAsync(HostProfileImportService.ImportSecureCrtDirectory(folder.Path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                                              System.Runtime.InteropServices.COMException)
            {
                ShowImportStatus(
                    $"INI 프로필 가져오기 실패: {error.Message}",
                    $"INI profile import failed: {error.Message}",
                    false);
            }
        }

        private async void ImportSftpSiteManager_Click(object sender, RoutedEventArgs e)
        {
            if (OwnerWindowHandle == IntPtr.Zero)
            {
                ShowImportStatus("파일 선택 창을 열 수 없습니다.", "The file picker is unavailable.", false);
                return;
            }
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".xml");
                InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
                var file = await picker.PickSingleFileAsync();
                if (file is null || string.IsNullOrWhiteSpace(file.Path)) return;
                await ImportProfilesAsync(HostProfileImportService.ImportSftpSiteManagerXml(file.Path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                              ArgumentException or System.Xml.XmlException or
                                              System.Runtime.InteropServices.COMException)
            {
                ShowImportStatus(
                    $"SFTP Site Manager XML 가져오기 실패: {error.Message}",
                    $"SFTP Site Manager XML import failed: {error.Message}",
                    false);
            }
        }

        private async Task ImportProfilesAsync(HostProfileImportBatch batch)
        {
            var result = await HostImportPreviewDialog.ShowAsync(XamlRoot, batch);
            if (result is null) return;
            var warningCount = batch.Warnings.Count;
            ShowImportStatus(
                $"가져오기 완료 · 추가 {result.Added} · 갱신 {result.Updated} · 건너뜀 {result.Skipped} · 실패 {result.Failed} · 검토 {warningCount}",
                $"Import complete · {result.Added} added · {result.Updated} updated · {result.Skipped} skipped · {result.Failed} failed · {warningCount} warning(s)",
                result.Failed == 0);
            SettingsChanged?.Invoke(this, new SettingsChangedEventArgs(SettingChangeKind.HostProfiles));
        }

        private void ShowImportStatus(string korean, string english, bool succeeded)
        {
            ImportStatusText.Text = Loc.T(korean, english);
            ImportStatusText.Foreground = ThemeResources.Brush(this, succeeded ? "StatusGreen" : "StatusRed");
            ImportStatusText.Visibility = Visibility.Visible;
        }

        private async Task LoadInstalledFontsAsync()
        {
            try
            {
                _installedFonts = await InstalledFontCatalog.GetAsync();
                PopulateFontChoices(SettingsService.Current);
            }
            catch (Exception error)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Installed font enumeration failed: {error.GetType().Name}");
            }
        }

        private void PopulateFontChoices(AppSettings settings)
        {
            var wasLoading = _loading;
            _loading = true;
            try
            {
                var current = settings.TerminalFontFamily.Trim();
                var choices = TerminalFontCatalog.GetChoices(_installedFonts, current);
                // A configured font that is not in the list is shown but never replaced;
                // the setting only changes when the user picks another font.
                FontFamilyCombo.PlaceholderText = Loc.T($"{current} (현재 설정)", $"{current} (current setting)");
                FontFamilyCombo.ItemsSource = choices;
                FontFamilyCombo.SelectedItem = choices.FirstOrDefault(font =>
                    string.Equals(font, current, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _loading = wasLoading;
            }
        }

        private void FontFamilyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || FontFamilyCombo.SelectedItem is not string font)
                return;

            SettingsService.Current.TerminalFontFamily = font;
            CommitChangesNow(SettingChangeKind.TerminalAppearance);
        }

        private void NumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_loading)
                return;

            if (double.IsNaN(sender.Value))
                return;

            var settings = SettingsService.Current;
            var value = (int)sender.Value;
            if (ReferenceEquals(sender, FontSizeBox)) settings.TerminalFontSize = value;
            else if (ReferenceEquals(sender, ScrollbackBox)) settings.TerminalScrollbackLines = value;
            else if (ReferenceEquals(sender, LongPasteLinesBox)) settings.TerminalLongPasteLines = value;
            else if (ReferenceEquals(sender, LongPasteCharactersBox)) settings.TerminalLongPasteCharacters = value;
            else if (ReferenceEquals(sender, DefaultPortBox)) settings.DefaultSshPort = value;
            else if (ReferenceEquals(sender, KeepAliveBox)) settings.DefaultKeepAliveSeconds = value;
            else if (ReferenceEquals(sender, SftpRetryCountBox)) settings.SftpRetryCount = value;
            else if (ReferenceEquals(sender, SftpWorkersBox)) settings.SftpTransferWorkers = value;
            else if (ReferenceEquals(sender, HistoryDaysBox)) settings.HistoryRetentionDays = value;
            else if (ReferenceEquals(sender, MainWidthBox)) settings.MainWindowWidth = value;
            else if (ReferenceEquals(sender, MainHeightBox)) settings.MainWindowHeight = value;
            else if (ReferenceEquals(sender, PanelWidthBox)) settings.RightPanelWidth = value;

            var kind = ReferenceEquals(sender, FontSizeBox) || ReferenceEquals(sender, ScrollbackBox)
                ? SettingChangeKind.TerminalAppearance
                : ReferenceEquals(sender, LongPasteLinesBox) || ReferenceEquals(sender, LongPasteCharactersBox)
                    ? SettingChangeKind.TerminalFeatures
                : ReferenceEquals(sender, DefaultPortBox)
                    ? SettingChangeKind.ConnectionPort
                    : ReferenceEquals(sender, KeepAliveBox)
                        ? SettingChangeKind.ConnectionKeepAlive
                        : ReferenceEquals(sender, SftpRetryCountBox) || ReferenceEquals(sender, SftpWorkersBox)
                            ? SettingChangeKind.Sftp
                        : ReferenceEquals(sender, HistoryDaysBox)
                            ? SettingChangeKind.History
                            : SettingChangeKind.Window;

            QueueChanges(kind);
        }

        private void QueueChanges(SettingChangeKind changes)
        {
            _pendingChanges |= changes;
            ShowSaveStatus("저장 중…", "Saving…", "TextMuted");
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void CommitChangesNow(SettingChangeKind changes)
        {
            _pendingChanges |= changes;
            _saveTimer.Stop();
            CommitPendingChanges();
        }

        private void CommitPendingChanges()
        {
            var changes = _pendingChanges;
            if (_loading || changes == SettingChangeKind.None)
                return;

            var result = SettingsService.Save();
            if (!result.Succeeded)
            {
                // Keep every dirty flag so "Retry save" or the next edit can retry the
                // complete in-memory settings snapshot. No persistence exception escapes
                // this dispatcher callback.
                _pendingChanges |= changes;
                ShowSaveFailure(result.Error);
                return;
            }

            _pendingChanges &= ~changes;

            if (changes.HasFlag(SettingChangeKind.Language))
                RefreshLanguage();

            ShowSaveStatus("자동 저장됨", "Saved automatically", "StatusGreen");

            if (changes.HasFlag(SettingChangeKind.Theme))
                ThemeChanged?.Invoke(this, SettingsService.Current.Theme);

            SettingsChanged?.Invoke(this, new SettingsChangedEventArgs(changes));
            Saved?.Invoke(this, EventArgs.Empty);
        }

        private void ShowSaveFailure(Exception? error)
        {
            var (ko, en) = error switch
            {
                // Trying again cannot work in this run, and the next start reads the old file.
                SettingsFileUnreadException =>
                    ("저장 안 됨 — 시작할 때 설정 파일을 읽지 못했습니다. 지금 바꾼 내용은 Sutty를 다시 시작하면 사라집니다.",
                        "Not saved — the settings file could not be read at startup. Changes made now are lost when Sutty restarts."),
                UnauthorizedAccessException or System.Security.SecurityException =>
                    ("저장 실패 — 파일 접근 권한을 확인하세요.",
                        "Save failed — check file permissions."),
                IOException =>
                    ("저장 실패 — 설정 파일을 사용할 수 없습니다. 다시 시도하세요.",
                        "Save failed — the settings file is unavailable. Try again."),
                _ =>
                    ("저장 실패 — 다시 시도하세요.", "Save failed — try again."),
            };

            SavedText.Visibility = Visibility.Collapsed;
            SaveErrorText.Text = Loc.T(ko, en);
            RetrySaveButton.Visibility = error is SettingsFileUnreadException ? Visibility.Collapsed : Visibility.Visible;
            SaveErrorBar.Visibility = Visibility.Visible;
            System.Diagnostics.Debug.WriteLine($"Settings save failed: {error}");
        }

        private void ShowSaveStatus(string korean, string english, string brushKey)
        {
            if (_pendingChanges == SettingChangeKind.None)
                SaveErrorBar.Visibility = Visibility.Collapsed;
            SavedText.Text = Loc.T(korean, english);
            SavedText.Foreground = ThemeResources.Brush(this, brushKey);
            SavedText.Visibility = Visibility.Visible;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingChanges != SettingChangeKind.None)
                CommitChangesNow(_pendingChanges);
        }

        private void SettingsPanel_Loaded(object sender, RoutedEventArgs e)
        {
            SettingsNav.IsPaneOpen = SettingsNav.DisplayMode == NavigationViewDisplayMode.Expanded;
            LoadSettingsControls(SettingsService.Current);
            if (SecurityPane.Visibility == Visibility.Visible) KnownHostsPanel.RefreshFromStore();
            if (AboutPane.Visibility == Visibility.Visible) _ = RefreshDatabaseUsageAsync();
        }

        private void SettingsPanel_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_pendingChanges != SettingChangeKind.None)
            {
                _saveTimer.Stop();
                CommitPendingChanges();
            }
        }
    }
}
