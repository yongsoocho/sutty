using Microsoft.Windows.Storage.Pickers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using sutty.Core.Models;
using sutty.Core.Routing;
using sutty.Setting;
using sutty.UI.Services;
using sutty.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public delegate Task HomeConnectRequestedEventHandler(object? sender, SshConnectionInfo info);

/// <summary>Creates a real SSH/SFTP connection and optionally saves a reusable host profile.</summary>
public sealed partial class HomePanel : UserControl
{
    private const int MaxSavedKeyPaths = 12;
    private const int MaxRecentTags = 20;
    private const int MaxConnectionTags = 16;

    private readonly List<string> _keyPathHistory = [];
    private SshAuthMethod _authMethod = SshAuthMethod.Password;
    private SavedHostBinding? _saved;
    // The password fields hold what the vault had for that host, not what the user typed.
    private bool _savedSecretsLoaded;
    // The user chose to edit that host, so a new address changes it instead of making another host.
    private bool _editingSaved;
    private string _editTitle = "";
    private string? _savedSignIn;
    internal bool IsEditing => _editingSaved;
    internal bool CanSaveEdit => _editingSaved && _oneTimeBastionBaseline is null;
    internal bool Submitting => _connectInFlight;
    internal Func<SshConnectionInfo, Task<bool>>? SaveEdit { get; set; }
    internal event Action? EditorChanged;
    internal event Action? SavedWithoutConnecting;
    // The form edits the first tunnel of a saved host. The others stay as they are.
    private SshPortForwardingRule[] _otherForwardings = [];
    private bool _connectInFlight;

    public event HomeConnectRequestedEventHandler? ConnectRequested;
    public IntPtr OwnerWindowHandle { get; set; }
    public ObservableCollection<string> Tags { get; } = [];

    private void AuthenticationChoices_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 420;
        // An empty column still adds its spacing, so two buttons share the four columns instead.
        foreach (var button in new[] { AuthPasswordBtn, AuthKeyBtn, AuthAgentBtn, AuthKeyboardBtn })
            Grid.SetColumnSpan(button, compact ? 2 : 1);
        Grid.SetColumn(AuthKeyBtn, compact ? 2 : 1);
        Grid.SetColumn(AuthAgentBtn, compact ? 0 : 2);
        Grid.SetRow(AuthAgentBtn, compact ? 1 : 0);
        Grid.SetColumn(AuthKeyboardBtn, compact ? 2 : 3);
        Grid.SetRow(AuthKeyboardBtn, compact ? 1 : 0);
    }

    public HomePanel()
    {
        InitializeComponent();
        RefreshRouteLabels();
        GroupBox.TextChanged += (_, _) => UpdateOrganizationHeader();
        EnvironmentCombo.SelectionChanged += (_, _) => UpdateOrganizationHeader();
        UpdateOrganizationHeader();

        var settings = SettingsService.Current;
        ApplyConnectionDefaults();
        if (Enum.TryParse<SshAuthMethod>(settings.LastAuthMethod, true, out var savedMethod) &&
            Enum.IsDefined(savedMethod))
        {
            _authMethod = savedMethod;
        }

        settings.RecentPrivateKeyPaths ??= [];
        _keyPathHistory.AddRange(settings.RecentPrivateKeyPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSavedKeyPaths));
        KeyPathBox.ItemsSource = _keyPathHistory;
        if (_authMethod == SshAuthMethod.PublicKey && _keyPathHistory.Count > 0)
            KeyPathBox.Text = _keyPathHistory[0];

        UpdateAuthUi();
        UpdateProfileOptions();
        RefreshProxyCommandPreview();
        ActualThemeChanged += (_, _) => UpdateAuthUi();
    }

    private bool IsTelnet => (ProtocolCombo?.SelectedItem as ComboBoxItem)?.Tag is "Telnet";

    private static string DefaultPort(bool telnet) => telnet ? "23" : SettingsService.Current.DefaultSshPort.ToString();

    private void ProtocolCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AdvancedExpander is null) return; // Still being built.
        // Only the other protocol's own default is replaced. A port the user or a saved host chose stays.
        if (PortBox.Text.Length == 0 || PortBox.Text == DefaultPort(!IsTelnet)) PortBox.Text = DefaultPort(IsTelnet);
        if (IsTelnet) EndOneTimeBastion();
        ClearFormStatus();
        UpdateAuthUi();
        UpdateProfileOptions();
    }

    public void ApplyConnectionDefaults(bool applyPort = true, bool applyKeepAlive = true)
    {
        var settings = SettingsService.Current;
        if (applyPort && !IsTelnet)
            PortBox.Text = settings.DefaultSshPort.ToString();
        if (applyKeepAlive)
            KeepAliveBox.Value = settings.DefaultKeepAliveSeconds;
    }

    public void RefreshLanguage()
    {
        Bindings.Update();
        UpdateOrganizationHeader();
        RefreshRouteLabels();
        UpdateProfileOptions();
        RefreshProxyCommandPreview();
        RefreshSavedBastions();
        RefreshBastionPath();
    }

    /// <summary>Loads a saved-host or history draft. Secrets are supplied only from the encrypted vault.</summary>
    public void ApplyConnectionDraft(SshConnectionInfo draft, bool editSaved = false)
    {
        EndOneTimeBastion();
        ClearFormStatus();
        AdvancedExpander.IsExpanded = false;
        _submitted = null; // A connection that is still being made belongs to what the form held before.
        _reconnected = draft.TerminalEncoding is { } encoding
            ? (draft.Host?.Trim() ?? "", draft.Port, draft.Username.Trim(), encoding) : null;
        ProtocolCombo.SelectedIndex = draft.IsTelnet ? 1 : 0;
        HostBox.Text = draft.Host?.Trim() ?? "";
        PortBox.Text = (draft.Port is >= 1 and <= 65535 ? draft.Port : 22).ToString();
        DisplayNameBox.Text = draft.DisplayName?.Trim() ?? "";
        UsernameBox.Text = draft.Username?.Trim() ?? "";

        _authMethod = Enum.IsDefined(draft.AuthMethod)
            ? draft.AuthMethod
            : SshAuthMethod.Password;
        PasswordBox.Password = draft.Password ?? "";
        PassphraseBox.Password = draft.Passphrase ?? "";
        KeyPathBox.Text = _authMethod == SshAuthMethod.PublicKey
            ? draft.PrivateKeyPath?.Trim() ?? ""
            : "";

        _updatingBastion = true;
        try
        {
            SelectRoute(draft.Route?.Type ?? ConnectionRouteType.Direct);
            ProxyHostBox.Text = draft.Route?.Host ?? "";
            ProxyPortBox.Text = draft.Route is { Port: > 0 } ? draft.Route.Port.ToString() : "";
            ProxyUsernameBox.Text = draft.Route?.Username ?? "";
            ProxyPasswordBox.Password = draft.Route?.Password ?? "";
            if (draft.Route is not null)
            {
                JumpAuthCombo.SelectedItem = JumpAuthCombo.Items
                    .OfType<ComboBoxItem>()
                    .FirstOrDefault(item => string.Equals(
                        item.Tag as string,
                        draft.Route.AuthMethod.ToString(),
                        StringComparison.Ordinal))
                    ?? JumpAuthCombo.Items[0];
                JumpKeyPathBox.Text = draft.Route.PrivateKeyPath ?? "";
                JumpPassphraseBox.Password = draft.Route.Passphrase ?? "";
                ProxyCommandBox.Text = draft.Route.Command ?? "";
            }
            SavedBastionCombo.SelectedIndex = SavedBastionCombo.Items.Count > 0 ? 0 : -1;
            BastionStatusText.Visibility = Visibility.Collapsed;
            _appliedBastion = BastionIdentity();
        }
        finally { _updatingBastion = false; }
        RefreshBastionPath();
        RefreshProxyCommandPreview();
        StrictRouteCheck.IsChecked = draft.RoutePolicy?.DisableDirect == true;

        var forwarding = draft.PortForwardings?.FirstOrDefault();
        SelectForwarding(forwarding?.Type);
        if (forwarding is not null)
        {
            ForwardBindHostBox.Text = forwarding.BindHost;
            ForwardBindPortBox.Text = forwarding.BindPort.ToString();
            ForwardDestinationHostBox.Text = forwarding.DestinationHost;
            ForwardDestinationPortBox.Text = forwarding.DestinationPort.ToString();
        }

        _otherForwardings = draft.PortForwardings?.Skip(1).ToArray() ?? [];

        _saved = SavedHostBinding.Create(draft.SavedHostId, draft.CredentialId,
            draft.Host, draft.Port is >= 1 and <= 65535 ? draft.Port : 22, draft.Username)
            is { } binding ? binding with { IsTelnet = draft.IsTelnet } : null;
        _savedSecretsLoaded = _saved?.CredentialId is not null ||
            PasswordBox.Password.Length + PassphraseBox.Password.Length + ProxyPasswordBox.Password.Length + JumpPassphraseBox.Password.Length > 0;
        _savedSignIn = _saved?.CredentialId is not null && draft.Route is { } savedRoute
            ? TypedKey(savedRoute, _authMethod, KeyPathBox.Text) : null;
        _editTitle = draft.Title;
        _editingSaved = editSaved && _saved is not null;
        // Connecting changes a saved host only when the user asked to edit it or checks this box.
        SaveProfileCheck.IsChecked = _editingSaved || draft.SaveProfile;
        RememberCredentialCheck.IsChecked = draft.RememberCredential && _saved?.CredentialId is not null;
        GroupBox.Text = draft.GroupName?.Trim() ?? "";
        FavoriteCheck.IsChecked = draft.IsFavorite;
        SelectEnvironment(draft.Environment);
        UpdateProfileOptions();

        if (_authMethod == SshAuthMethod.PublicKey &&
            !string.IsNullOrWhiteSpace(KeyPathBox.Text) &&
            !_keyPathHistory.Contains(KeyPathBox.Text, StringComparer.OrdinalIgnoreCase))
        {
            _keyPathHistory.Insert(0, KeyPathBox.Text);
            TrimKeyHistory();
            KeyPathBox.ItemsSource = _keyPathHistory.ToList();
        }

        Tags.Clear();
        foreach (var tag in (draft.Tags ?? [])
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxConnectionTags))
        {
            Tags.Add(tag);
        }

        OrganizationExpander.IsExpanded = !_editingSaved && (draft.SaveProfile ||
            _saved is not null ||
            !string.IsNullOrWhiteSpace(draft.DisplayName) ||
            !string.IsNullOrWhiteSpace(draft.GroupName) ||
            Tags.Count > 0 ||
            draft.IsFavorite);
        AddTagButton.IsEnabled = Tags.Count < MaxConnectionTags;
        UpdateAuthUi();

        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsTelnet || _editingSaved || string.IsNullOrWhiteSpace(HostBox.Text))
                HostBox.Focus(FocusState.Programmatic);
            else if (string.IsNullOrWhiteSpace(UsernameBox.Text))
                UsernameBox.Focus(FocusState.Programmatic);
            else if (_authMethod == SshAuthMethod.Password)
                PasswordBox.Focus(FocusState.Programmatic);
            else if (string.IsNullOrWhiteSpace(KeyPathBox.Text))
                KeyPathBox.Focus(FocusState.Programmatic);
            else
                PassphraseBox.Focus(FocusState.Programmatic);
        });
    }

    private void PortBox_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
        => args.Cancel = args.NewText.Any(character => !char.IsAsciiDigit(character));

    private void AuthButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag || !int.TryParse(tag, out var index))
            return;

        var requested = (SshAuthMethod)index;
        if (!Enum.IsDefined(requested))
            return;

        _authMethod = requested;
        ClearFormStatus();
        if (_authMethod == SshAuthMethod.PublicKey &&
            string.IsNullOrWhiteSpace(KeyPathBox.Text) && _keyPathHistory.Count > 0)
        {
            KeyPathBox.Text = _keyPathHistory[0];
        }

        SettingsService.Current.LastAuthMethod = _authMethod.ToString();
        PersistSettings();
        UpdateAuthUi();
        UpdateProfileOptions();
    }

    private void RouteCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProxyPanel is null || ProxyPortBox is null)
            return;

        var type = SelectedRouteType();
        var usesHost = type is ConnectionRouteType.HttpConnect or ConnectionRouteType.Socks4 or
            ConnectionRouteType.Socks5 or ConnectionRouteType.SshJump;
        ProxyPanel.Visibility = usesHost ? Visibility.Visible : Visibility.Collapsed;
        ProxyCommandPanel.Visibility = type == ConnectionRouteType.ExternalProxyCommand
            ? Visibility.Visible
            : Visibility.Collapsed;
        JumpOptionsPanel.Visibility = type == ConnectionRouteType.SshJump
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (BastionProfilePanel is not null)
            BastionProfilePanel.Visibility = JumpOptionsPanel.Visibility;
        ResetBastionSelection(clearSecrets: !_updatingBastion);
        RefreshJumpAuthenticationUi();
        RefreshRouteLabels();

        if (usesHost && string.IsNullOrWhiteSpace(ProxyPortBox.Text))
            ProxyPortBox.Text = type switch
            {
                ConnectionRouteType.HttpConnect => "8080",
                ConnectionRouteType.SshJump => "22",
                _ => "1080",
            };

        RefreshProxyCommandPreview();
        RefreshBastionPath();
    }

    private void RefreshRouteLabels()
    {
        var isJump = SelectedRouteType() == ConnectionRouteType.SshJump;
        RouteHostLabel.Text = isJump
            ? Loc.T("점프 호스트", "JUMP HOST")
            : Loc.T("프록시 주소", "PROXY HOST");
        AutomationProperties.SetName(ProxyHostBox, RouteHostLabel.Text);
        ProxyUsernameBox.Header = isJump
            ? Loc.T("점프 호스트 사용자", "Jump-host user")
            : Loc.T("프록시 사용자 (선택)", "Proxy user (optional)");
        ProxyPasswordBox.Header = isJump
            ? Loc.T("점프 호스트 비밀번호", "Jump-host password")
            : Loc.T("프록시 비밀번호 (선택)", "Proxy password (optional)");
    }

    private Func<bool>? _focusRequest;

    /// <summary>Moves keyboard focus to the first Quick Connect field, now or once it is on screen.</summary>
    public void FocusHost(Func<bool> stillCurrent)
    {
        HostBox.Loaded -= HostBox_Ready;
        if (!stillCurrent() || HostBox.Focus(FocusState.Programmatic) || HostBox.IsLoaded) return;
        _focusRequest = stillCurrent;
        HostBox.Loaded += HostBox_Ready;
    }

    private void HostBox_Ready(object sender, RoutedEventArgs e)
    {
        HostBox.Loaded -= HostBox_Ready;
        if (_focusRequest?.Invoke() == true) HostBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Clears every transient authentication value before the cached Home surface is
    /// hidden. Non-secret connection fields remain available for the user's draft.
    /// </summary>
    public void ClearTransientSecrets()
    {
        PasswordBox.Password = "";
        PassphraseBox.Password = "";
        ProxyPasswordBox.Password = "";
        JumpPassphraseBox.Password = "";
        _savedSecretsLoaded = false;
        ResetBastionSelection(clearSecrets: false);
        EndOneTimeBastion();
    }

    // The form still holds the name, tags and tunnels of a saved host, and perhaps its password,
    // but names another server now. Nothing of that may go there unnoticed.
    private void LeaveSavedHost()
    {
        var clearedSecrets = _savedSecretsLoaded;
        if (clearedSecrets) ClearTransientSecrets();
        _saved = null;
        _editingSaved = false;
        _otherForwardings = [];
        SelectForwarding(null);
        DisplayNameBox.Text = "";
        GroupBox.Text = "";
        FavoriteCheck.IsChecked = false;
        SelectEnvironment(null);
        Tags.Clear();
        AddTagButton.IsEnabled = true;
        UpdateProfileOptions();
        if (clearedSecrets)
            ShowFormError(PasswordBox,
                "저장된 호스트와 다른 서버입니다. 새 호스트로 연결하도록 저장된 비밀번호·이름·그룹·태그·터널을 비웠습니다. 인증 정보를 입력한 뒤 다시 연결하세요.",
                "This is not the saved host's server. Its password, name, group, tags and tunnels were cleared so that this connects as a new host. Enter the credentials, then connect again.");
        else
            ShowFormError(HostBox,
                "저장된 호스트와 다른 서버입니다. 새 호스트로 연결하도록 저장된 이름·그룹·태그·터널을 비웠습니다. 확인한 뒤 다시 연결하세요.",
                "This is not the saved host's server. Its name, group, tags and tunnels were cleared so that this connects as a new host. Review the form, then connect again.");
    }

    private void ProxyCommandInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        ClearFormStatus();
        RefreshProxyCommandPreview();
        RefreshBastionPath();
    }

    private void RefreshProxyCommandPreview()
    {
        if (ProxyCommandPreviewText is null || ProxyCommandBox is null ||
            HostBox is null || PortBox is null || UsernameBox is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ProxyCommandBox.Text))
        {
            ProxyCommandPreviewText.Text = Loc.T(
                "실행 미리보기는 명령을 입력하면 표시됩니다.",
                "The execution preview appears after you enter a command.");
            ProxyCommandPreviewText.Foreground = ThemeResources.Brush(this, "TextMuted");
            return;
        }

        if (!int.TryParse(PortBox.Text, out var port))
        {
            ProxyCommandPreviewText.Text = Loc.T(
                "실행 미리보기 · 대상 포트를 확인하세요.",
                "Execution preview · check the target port.");
            ProxyCommandPreviewText.Foreground = ThemeResources.Brush(this, "StatusRed");
            return;
        }

        try
        {
            var expanded = ProxyCommandTemplate.Expand(
                ProxyCommandBox.Text,
                HostBox.Text,
                port,
                UsernameBox.Text);
            ProxyCommandPreviewText.Text = Loc.T(
                $"실행 미리보기 · {expanded}",
                $"Execution preview · {expanded}");
            ProxyCommandPreviewText.Foreground = ThemeResources.Brush(this, "TextMuted");
        }
        catch (RoutePolicyViolationException error)
        {
            ProxyCommandPreviewText.Text = Loc.T(
                $"실행할 수 없음 · {error.Message}",
                $"Cannot execute · {error.Message}");
            ProxyCommandPreviewText.Foreground = ThemeResources.Brush(this, "StatusRed");
        }
    }

    private ConnectionRouteType SelectedRouteType()
    {
        var value = (RouteCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return Enum.TryParse<ConnectionRouteType>(value, out var type)
            ? type
            : ConnectionRouteType.Direct;
    }

    private void SelectRoute(ConnectionRouteType type)
    {
        RouteCombo.SelectedItem = RouteCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(
                item.Tag as string,
                type.ToString(),
                StringComparison.Ordinal))
            ?? RouteCombo.Items[0];
    }

    private void JumpAuthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (JumpKeyPanel is null)
            return;
        ResetBastionSelection(clearSecrets: !_updatingBastion);
        RefreshJumpAuthenticationUi();
    }

    private void RefreshJumpAuthenticationUi()
    {
        if (JumpKeyPanel is null || ProxyPasswordBox is null) return;
        var isJump = SelectedRouteType() == ConnectionRouteType.SshJump;
        var authMethod = SelectedJumpAuthMethod();
        var showKey = isJump && authMethod == SshAuthMethod.PublicKey;
        var showPassword = !isJump || authMethod == SshAuthMethod.Password;
        JumpKeyPanel.Visibility = showKey ? Visibility.Visible : Visibility.Collapsed;
        ProxyPasswordBox.Visibility = showPassword ? Visibility.Visible : Visibility.Collapsed;
    }

    private SshAuthMethod SelectedJumpAuthMethod()
    {
        var value = (JumpAuthCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return Enum.TryParse<SshAuthMethod>(value, out var method) &&
               method is SshAuthMethod.Password or SshAuthMethod.PublicKey or SshAuthMethod.Agent
            ? method
            : SshAuthMethod.Password;
    }

    private void ForwardingTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ForwardingPanel is null || ForwardDestinationPanel is null)
            return;
        var type = SelectedForwardingType();
        ForwardingPanel.Visibility = type is null ? Visibility.Collapsed : Visibility.Visible;
        ForwardDestinationPanel.Visibility = type == SshPortForwardingType.Dynamic
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private SshPortForwardingType? SelectedForwardingType()
    {
        var value = (ForwardingTypeCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return Enum.TryParse<SshPortForwardingType>(value, out var type) ? type : null;
    }

    private void SelectForwarding(SshPortForwardingType? type)
    {
        var tag = type?.ToString() ?? "None";
        ForwardingTypeCombo.SelectedItem = ForwardingTypeCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            ?? ForwardingTypeCombo.Items[0];
    }

    private void UpdateProtocolHint() => ProtocolHint.Text = _editingSaved
        ? Loc.T($"{_editTitle} · 저장하기 전에는 바뀌지 않습니다.", $"{_editTitle} · Changes apply when you save.")
        : IsTelnet
        ? Loc.T("연결 후 터미널에서 로그인합니다.", "Sign in at the terminal after connecting.")
        : Loc.T("SSH와 SFTP를 하나의 작업 공간에서 시작합니다.", "Start SSH and SFTP in one workspace.");

    private void UpdateAuthUi()
    {
        StyleAuthButton(AuthPasswordBtn, _authMethod == SshAuthMethod.Password);
        StyleAuthButton(AuthKeyBtn, _authMethod == SshAuthMethod.PublicKey);
        StyleAuthButton(AuthAgentBtn, _authMethod == SshAuthMethod.Agent);
        StyleAuthButton(AuthKeyboardBtn, _authMethod == SshAuthMethod.KeyboardInteractive);
        // Telnet has no sign-in of its own. The server asks in the terminal.
        var ssh = !IsTelnet;
        UpdateProtocolHint();
        Grid.SetColumn(PortField, ssh ? 1 : 0);
        UsernameField.Visibility = AuthenticationSection.Visibility = AdvancedExpander.Visibility = ssh ? Visibility.Visible : Visibility.Collapsed;
        PasswordPanel.Visibility = ssh && _authMethod is SshAuthMethod.Password or SshAuthMethod.KeyboardInteractive
            ? Visibility.Visible
            : Visibility.Collapsed;
        KeyPanel.Visibility = ssh && _authMethod == SshAuthMethod.PublicKey
            ? Visibility.Visible
            : Visibility.Collapsed;
        AgentPanel.Visibility = ssh && _authMethod == SshAuthMethod.Agent
            ? Visibility.Visible
            : Visibility.Collapsed;
        KeyboardInteractiveHint.Visibility = _authMethod == SshAuthMethod.KeyboardInteractive
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void StyleAuthButton(Button button, bool selected)
    {
        button.BorderBrush = ThemeResources.Brush(this, selected ? "AccentBlue" : "InputBorder");
        button.Background = ThemeResources.Brush(this, selected ? "AccentTint" : "InputBg");
        button.Foreground = ThemeResources.Brush(this, selected ? "TextPrimary" : "TextMuted");
    }

    private void UpdateOrganizationHeader()
    {
        var label = Loc.T("이름·그룹·태그", "Name, group and tags");
        var group = GroupBox.Text.Trim();
        if (group.Length > 0) label += " · " + group;
        if (EnvironmentCombo.SelectedItem is ComboBoxItem { Tag: not "Unclassified" } environment)
            label += " · " + environment.Content;
        OrganizationHeader.Text = label;
    }

    private void SaveProfileCheck_Changed(object sender, RoutedEventArgs e) => UpdateProfileOptions();

    private void UpdateProfileOptions()
    {
        SaveProfileRow.Visibility = _editingSaved ? Visibility.Collapsed : Visibility.Visible;
        SaveProfileHint.Visibility = _saved is null ? Visibility.Visible : Visibility.Collapsed;
        ConnectButton.Visibility = CanSaveEdit ? Visibility.Collapsed : Visibility.Visible;
        UpdateProtocolHint();
        EditorChanged?.Invoke();
        SaveProfileText.Text = _saved is null
            ? Loc.T("연결되면 이 서버를 저장", "Save this host after connecting")
            : Loc.T("연결에 성공하면 저장된 호스트를 이 내용으로 갱신", "Update the saved host with these details after connecting");
        var saveProfile = SaveProfileCheck.IsChecked == true && _oneTimeBastionBaseline is null;
        RememberCredentialCheck.Visibility = saveProfile && !IsTelnet && _authMethod != SshAuthMethod.Agent
            ? Visibility.Visible : Visibility.Collapsed;
        RememberCredentialCheck.IsEnabled = saveProfile && !IsTelnet && _authMethod != SshAuthMethod.Agent;
        if (!RememberCredentialCheck.IsEnabled)
            RememberCredentialCheck.IsChecked = false;
    }

    private async void BrowseKey_Click(object sender, RoutedEventArgs e)
    {
        PickFileResult? file;
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var ssh = Path.Combine(home, ".ssh");
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(OwnerWindowHandle);
            var picker = new FileOpenPicker(windowId)
            {
                SuggestedFolder = Directory.Exists(ssh) ? ssh : home
            };
            picker.FileTypeFilter.Add(".pem");
            picker.FileTypeFilter.Add(".key");
            picker.FileTypeFilter.Add(".ppk");
            picker.FileTypeFilter.Add("*");
            file = await picker.PickSingleFileAsync();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Key picker failed: {error.GetType().Name}");
            ShowFormError(KeyPathBox, "파일 선택 창을 열 수 없습니다. 키 파일 경로를 직접 입력하세요.",
                "The file picker is unavailable. Enter the key file path.");
            return;
        }
        if (file is null) return;
        KeyPathBox.Text = file.Path;
        RememberKeyPath(file.Path);
    }

    private void KeyPathBox_GotFocus(object sender, RoutedEventArgs e)
    {
        UpdateKeyPathSuggestions(KeyPathBox.Text);
        KeyPathBox.IsSuggestionListOpen = _keyPathHistory.Count > 0;
    }

    private void KeyPathBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ClearFormStatus();
            UpdateKeyPathSuggestions(sender.Text);
        }
    }

    private void KeyPathBox_SuggestionChosen(
        AutoSuggestBox sender,
        AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string path)
            sender.Text = path;
    }

    private void UpdateKeyPathSuggestions(string text)
    {
        var query = text.Trim();
        var matches = _keyPathHistory
            .Where(path => query.Length == 0 || path.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        KeyPathBox.ItemsSource = matches;
        KeyPathBox.IsSuggestionListOpen = matches.Count > 0;
    }

    private void RememberKeyPath(string path)
    {
        path = path.Trim();
        if (path.Length == 0) return;

        _keyPathHistory.RemoveAll(saved => string.Equals(saved, path, StringComparison.OrdinalIgnoreCase));
        _keyPathHistory.Insert(0, path);
        TrimKeyHistory();

        SettingsService.Current.RecentPrivateKeyPaths = [.. _keyPathHistory];
        SettingsService.Current.LastAuthMethod = SshAuthMethod.PublicKey.ToString();
        PersistSettings();
        KeyPathBox.ItemsSource = _keyPathHistory.ToList();
    }

    private void TrimKeyHistory()
    {
        if (_keyPathHistory.Count > MaxSavedKeyPaths)
            _keyPathHistory.RemoveRange(MaxSavedKeyPaths, _keyPathHistory.Count - MaxSavedKeyPaths);
    }

    private async void AddTag_Click(object sender, RoutedEventArgs e)
    {
        if (Tags.Count >= MaxConnectionTags) return;

        var settings = SettingsService.Current;
        settings.RecentConnectionTags ??= [];
        var recent = settings.RecentConnectionTags
            .Where(tag => !string.IsNullOrWhiteSpace(tag) && !Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxRecentTags)
            .ToList();

        var input = new AutoSuggestBox
        {
            PlaceholderText = Loc.T("태그 이름", "Tag name"),
            ItemsSource = recent,
            MinWidth = 260,
        };
        input.TextChanged += (_, args) =>
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            var query = input.Text.Trim();
            input.ItemsSource = recent
                .Where(tag => query.Length == 0 || tag.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        };

        var dialog = new ContentDialog
        {
            Title = Loc.T("연결 태그 추가", "Add connection tag"),
            Content = input,
            PrimaryButtonText = Loc.T("추가", "Add"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary) return;

        var value = input.Text.Trim();
        if (value.Length is < 1 or > 32 || Tags.Contains(value, StringComparer.OrdinalIgnoreCase))
            return;

        Tags.Add(value);
        RememberTags();
        AddTagButton.IsEnabled = Tags.Count < MaxConnectionTags;
    }

    private void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag) return;
        var existing = Tags.FirstOrDefault(value => string.Equals(value, tag, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            Tags.Remove(existing);
        AddTagButton.IsEnabled = true;
    }

    private void RememberTags()
    {
        var settings = SettingsService.Current;
        settings.RecentConnectionTags ??= [];
        foreach (var tag in Tags.Reverse())
        {
            settings.RecentConnectionTags.RemoveAll(saved =>
                string.Equals(saved, tag, StringComparison.OrdinalIgnoreCase));
            settings.RecentConnectionTags.Insert(0, tag);
        }
        if (settings.RecentConnectionTags.Count > MaxRecentTags)
        {
            settings.RecentConnectionTags.RemoveRange(
                MaxRecentTags,
                settings.RecentConnectionTags.Count - MaxRecentTags);
        }
        PersistSettings();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
        => await SubmitConnectionAsync();

    private async void QuickConnectInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter || _connectInFlight)
            return;

        // The first Enter accepts an open private-key suggestion. A subsequent Enter
        // submits, matching ordinary TextBox and PasswordBox behaviour without racing
        // AutoSuggestBox's own selection handling.
        if (sender is AutoSuggestBox { IsSuggestionListOpen: true })
            return;

        e.Handled = true;
        await SubmitConnectionAsync(saveOnly: CanSaveEdit);
    }

    private void SecretInput_PasswordChanged(object sender, RoutedEventArgs e)
        => ClearFormStatus();

    internal async Task SubmitConnectionAsync(bool saveOnly = false)
    {
        if (_connectInFlight || (saveOnly && !CanSaveEdit))
            return;

        ClearFormStatus();
        var host = HostBox.Text.Trim();
        if (host.Length == 0)
        {
            ShowFormError(
                HostBox,
                "서버 주소를 입력하세요.",
                "Enter a server address.");
            return;
        }

        if (!IsTelnet && string.IsNullOrWhiteSpace(UsernameBox.Text))
        {
            ShowFormError(
                UsernameBox,
                "사용자 이름을 입력하세요.",
                "Enter a user name.");
            return;
        }

        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            ShowFormError(
                PortBox,
                "포트는 1~65535 사이여야 합니다.",
                "The port must be between 1 and 65535.");
            return;
        }

        if (_saved is { TypedRoute: null } loaded &&
            loaded.IsAnotherServer(host, port, IsTelnet ? "" : UsernameBox.Text.Trim(), route: "", IsTelnet))
        {
            // Without saving, another address is just another server, also while editing.
            if (!_editingSaved || SaveProfileCheck.IsChecked != true)
            {
                LeaveSavedHost();
                return;
            }
            // The same host at a new address. What signed in to the old one must not go to the new one.
            var hadSecrets = _savedSecretsLoaded;
            if (hadSecrets) ClearTransientSecrets();
            _saved = SavedHostBinding.Create(loaded.HostId, null, host, port, IsTelnet ? "" : UsernameBox.Text.Trim())!
                with { IsTelnet = IsTelnet };
            if (hadSecrets && !IsTelnet && _authMethod is SshAuthMethod.Password or SshAuthMethod.PublicKey)
            {
                ShowFormError(_authMethod == SshAuthMethod.Password ? PasswordBox : PassphraseBox,
                    "연결 대상이 바뀌어 저장된 비밀번호를 비웠습니다. 새 대상의 인증 정보를 입력한 뒤 다시 연결하세요. 저장하려면 변경한 내용을 다시 확인하세요.",
                    "The target changed, so the saved password was cleared. Enter the credentials for the new target and connect again. Review the changes before saving.");
                return;
            }
        }

        if (IsTelnet)
        {
            await SubmitTelnetAsync(host, port, saveOnly);
            return;
        }

        if (_authMethod == SshAuthMethod.PublicKey && string.IsNullOrWhiteSpace(KeyPathBox.Text))
        {
            ShowFormError(
                KeyPathBox,
                "개인 키 파일을 선택하세요.",
                "Choose a private-key file.");
            return;
        }

        SettingsService.Current.LastAuthMethod = _authMethod.ToString();
        if (_authMethod == SshAuthMethod.PublicKey)
            RememberKeyPath(KeyPathBox.Text);
        else
            PersistSettings();
        if (Tags.Count > 0)
            RememberTags();

        var saveProfile = SaveProfileCheck.IsChecked == true && _oneTimeBastionBaseline is null;
        var rememberCredential = saveProfile && RememberCredentialCheck.IsChecked == true;
        var selectedEnvironment = (EnvironmentCombo.SelectedItem as ComboBoxItem)?.Tag as string
            ?? "Unclassified";

        var routeType = SelectedRouteType();
        var strictRouteOnly = StrictRouteCheck.IsChecked == true;
        if (strictRouteOnly && routeType == ConnectionRouteType.Direct)
        {
            SettingsSaveStatusText.Text = Loc.T(
                $"엄격 경로에서는 프록시 또는 점프 경로를 선택해야 합니다. ({ConnectionRouteErrorCodes.StrictRouteDirectBlocked})",
                $"Strict route requires a proxy or jump route. ({ConnectionRouteErrorCodes.StrictRouteDirectBlocked})");
            SettingsSaveStatusText.Visibility = Visibility.Visible;
            RouteCombo.Focus(FocusState.Programmatic);
            return;
        }

        var proxyPort = 0;
        var routeUsesHost = routeType is ConnectionRouteType.HttpConnect or
            ConnectionRouteType.Socks4 or ConnectionRouteType.Socks5 or
            ConnectionRouteType.SshJump;
        if (routeUsesHost &&
            (string.IsNullOrWhiteSpace(ProxyHostBox.Text) ||
             !int.TryParse(ProxyPortBox.Text, out proxyPort) ||
             proxyPort is < 1 or > 65_535))
        {
            SettingsSaveStatusText.Text = Loc.T(
                "프록시 주소와 포트를 확인하세요.",
                "Check the proxy host and port.");
            SettingsSaveStatusText.Visibility = Visibility.Visible;
            ProxyHostBox.Focus(FocusState.Programmatic);
            return;
        }

        var jumpAuthMethod = SelectedJumpAuthMethod();
        if (routeType == ConnectionRouteType.SshJump &&
            string.IsNullOrWhiteSpace(ProxyUsernameBox.Text))
        {
            SettingsSaveStatusText.Text = Loc.T(
                "점프 호스트 사용자를 입력하세요.",
                "Enter the jump-host username.");
            SettingsSaveStatusText.Visibility = Visibility.Visible;
            ProxyUsernameBox.Focus(FocusState.Programmatic);
            return;
        }
        if (routeType == ConnectionRouteType.SshJump &&
            jumpAuthMethod == SshAuthMethod.PublicKey &&
            string.IsNullOrWhiteSpace(JumpKeyPathBox.Text))
        {
            SettingsSaveStatusText.Text = Loc.T(
                "점프 호스트 개인 키 경로를 입력하세요.",
                "Enter the jump-host private-key path.");
            SettingsSaveStatusText.Visibility = Visibility.Visible;
            JumpKeyPathBox.Focus(FocusState.Programmatic);
            return;
        }
        if (routeType == ConnectionRouteType.ExternalProxyCommand &&
            string.IsNullOrWhiteSpace(ProxyCommandBox.Text))
        {
            SettingsSaveStatusText.Text = Loc.T(
                "ProxyCommand를 입력하세요.",
                "Enter a ProxyCommand.");
            SettingsSaveStatusText.Visibility = Visibility.Visible;
            ProxyCommandBox.Focus(FocusState.Programmatic);
            return;
        }

        if (routeType == ConnectionRouteType.ExternalProxyCommand)
        {
            try
            {
                _ = ProxyCommandTemplate.Expand(
                    ProxyCommandBox.Text,
                    host,
                    port,
                    UsernameBox.Text);
            }
            catch (RoutePolicyViolationException error)
            {
                SettingsSaveStatusText.Text = Loc.T(
                    $"ProxyCommand 안전성 검사 실패: {error.Message}",
                    $"ProxyCommand safety check failed: {error.Message}");
                SettingsSaveStatusText.Visibility = Visibility.Visible;
                ProxyCommandBox.Focus(FocusState.Programmatic);
                return;
            }
        }

        List<SshPortForwardingRule> forwardings = [];
        if (SelectedForwardingType() is { } forwardingType)
        {
            if (!int.TryParse(ForwardBindPortBox.Text, out var bindPort) ||
                bindPort is < 1 or > 65_535 ||
                string.IsNullOrWhiteSpace(ForwardBindHostBox.Text))
            {
                SettingsSaveStatusText.Text = Loc.T(
                    "포워딩 바인드 주소와 포트를 확인하세요.",
                    "Check the forwarding bind host and port.");
                SettingsSaveStatusText.Visibility = Visibility.Visible;
                ForwardBindPortBox.Focus(FocusState.Programmatic);
                return;
            }

            var destinationPort = 0;
            if (forwardingType != SshPortForwardingType.Dynamic &&
                (string.IsNullOrWhiteSpace(ForwardDestinationHostBox.Text) ||
                 !int.TryParse(ForwardDestinationPortBox.Text, out destinationPort) ||
                 destinationPort is < 1 or > 65_535))
            {
                SettingsSaveStatusText.Text = Loc.T(
                    "포워딩 대상 주소와 포트를 확인하세요.",
                    "Check the forwarding destination host and port.");
                SettingsSaveStatusText.Visibility = Visibility.Visible;
                ForwardDestinationPortBox.Focus(FocusState.Programmatic);
                return;
            }

            forwardings.Add(new SshPortForwardingRule
            {
                Type = forwardingType,
                BindHost = ForwardBindHostBox.Text.Trim(),
                BindPort = bindPort,
                DestinationHost = forwardingType == SshPortForwardingType.Dynamic
                    ? "127.0.0.1"
                    : ForwardDestinationHostBox.Text.Trim(),
                DestinationPort = destinationPort,
            });
        }

        SettingsSaveStatusText.Visibility = Visibility.Collapsed;

        forwardings.AddRange(_otherForwardings);

        var route = new ConnectionRoute
        {
            Id = routeType == ConnectionRouteType.Direct
                ? "direct"
                : $"adhoc-{routeType.ToString().ToLowerInvariant()}",
            Type = routeType,
            Host = routeUsesHost ? ProxyHostBox.Text.Trim() : "",
            Port = routeUsesHost ? proxyPort : 0,
            Username = routeUsesHost ? ProxyUsernameBox.Text.Trim() : "",
            Password = routeUsesHost ? ProxyPasswordBox.Password : "",
            AuthMethod = routeType == ConnectionRouteType.SshJump
                ? jumpAuthMethod
                : SshAuthMethod.Password,
            PrivateKeyPath = routeType == ConnectionRouteType.SshJump &&
                             jumpAuthMethod == SshAuthMethod.PublicKey
                ? JumpKeyPathBox.Text.Trim()
                : "",
            Passphrase = routeType == ConnectionRouteType.SshJump &&
                         jumpAuthMethod == SshAuthMethod.PublicKey
                ? JumpPassphraseBox.Password
                : "",
            Command = routeType == ConnectionRouteType.ExternalProxyCommand
                ? ProxyCommandBox.Text.Trim()
                : "",
            ProxyDns = true,
        };
        // The user typed this form, and it only connected to the last host. Naming another server is a new host.
        var signIn = TypedKey(route, _authMethod, _authMethod == SshAuthMethod.PublicKey ? KeyPathBox.Text.Trim() : "");
        if (_saved?.IsAnotherServer(host, port, UsernameBox.Text.Trim(), signIn) == true)
            _saved = null;
        else if (_oneTimeBastionBaseline is null && _saved?.CredentialId is not null &&
                 _savedSignIn is not null && _savedSignIn != signIn)
        {
            // A changed route or key must not receive a credential for the original sign-in.
            _saved = _saved with { CredentialId = null };
            if (_savedSecretsLoaded)
            {
                ClearTransientSecrets();
                ShowFormError(HostBox,
                    "인증 방식이나 연결 경로가 바뀌어 저장된 인증 정보를 비웠습니다. 확인한 뒤 다시 시도하세요.",
                    "The sign-in method or route changed. Saved credentials were cleared. Review the fields and retry.");
                return;
            }
        }

        var info = new SshConnectionInfo
        {
            Host = host,
            Port = port,
            DisplayName = DisplayNameBox.Text.Trim(),
            Username = UsernameBox.Text.Trim(),
            AuthMethod = _authMethod,
            // Hidden fields keep their text while the user compares methods. Send only what the
            // selected method uses.
            Password = _authMethod is SshAuthMethod.Password or SshAuthMethod.KeyboardInteractive
                ? PasswordBox.Password : "",
            PrivateKeyPath = _authMethod == SshAuthMethod.PublicKey ? KeyPathBox.Text.Trim() : "",
            Passphrase = _authMethod == SshAuthMethod.PublicKey ? PassphraseBox.Password : "",
            KeepAliveSeconds = double.IsNaN(KeepAliveBox.Value) ? 0 : (int)KeepAliveBox.Value,
            Tags = [.. Tags],
            PortForwardings = forwardings,
            SavedHostId = _saved?.HostId,
            SaveProfile = saveProfile,
            RememberCredential = rememberCredential,
            CredentialId = _saved?.CredentialId,
            GroupName = saveProfile || _oneTimeBastionBaseline is not null ? GroupBox.Text.Trim() : "",
            Environment = saveProfile || _oneTimeBastionBaseline is not null ? selectedEnvironment : "Unclassified",
            IsFavorite = (saveProfile || _oneTimeBastionBaseline is not null) && FavoriteCheck.IsChecked == true,
            Route = route,
            RoutePolicy = new ConnectionRoutePolicy
            {
                DisableDirect = strictRouteOnly,
            },
        };

        if (_reconnected is { } tab && (tab.Host, tab.Port, tab.Username) == (host, port, info.Username))
            info.TerminalEncoding = tab.Encoding;
        if (_oneTimeBastionBaseline is not null)
            sutty.Command.BastionConnectionService.PrepareOneTimeConnection(info);
        await InvokeConnectRequestedAsync(info, saveOnly);
    }

    private const string TelnetKey = "telnet";

    private async Task SubmitTelnetAsync(string host, int port, bool saveOnly)
    {
        try { _ = new sutty.Core.Terminal.TelnetTerminal(host, port); } // Checks the address. Connects nothing.
        catch (ArgumentException)
        {
            ShowFormError(HostBox, "호스트 이름이나 IP 주소를 확인하세요.", "Check the host name or IP address.");
            return;
        }
        if (Tags.Count > 0) RememberTags();
        if (_saved?.IsAnotherServer(host, port, "", TelnetKey, telnet: true) == true) _saved = null;
        var save = SaveProfileCheck.IsChecked == true;
        await InvokeConnectRequestedAsync(new SshConnectionInfo
        {
            IsTelnet = true,
            Host = host,
            Port = port,
            DisplayName = DisplayNameBox.Text.Trim(),
            SavedHostId = _saved?.HostId,
            SaveProfile = save,
            Tags = [.. Tags],
            GroupName = save ? GroupBox.Text.Trim() : "",
            Environment = save ? (EnvironmentCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Unclassified" : "Unclassified",
            IsFavorite = save && FavoriteCheck.IsChecked == true,
        }, saveOnly);
    }

    /// <summary>
    /// Keeps the saved host that this form connected to, so connecting again does not save a second
    /// one. The same object travels from this form to the session, so a connection that another
    /// panel started meanwhile is not taken for this one.
    /// </summary>
    public void RememberConnected(SshConnectionInfo info)
    {
        if (!ReferenceEquals(info, _submitted)) return;
        _reconnected = null; // The next connection from here is one of its own.
        if (info.IsOneTimeBastion) return;
        var filledFromHost = _saved is { TypedRoute: null };
        _saved = SavedHostBinding.Create(info.SavedHostId, info.CredentialId, info.Host, info.Port, info.Username)
            is { } saved ? saved with
            {
                IsTelnet = info.IsTelnet,
                // From here on another address is another host again.
                TypedRoute = filledFromHost ? null
                    : info.IsTelnet ? TelnetKey : TypedKey(info.Route, info.AuthMethod, info.PrivateKeyPath),
            } : null;
        _savedSignIn = info.CredentialId is null ? null : TypedKey(info.Route, info.AuthMethod, info.PrivateKeyPath);
        _editingSaved = false;
        UpdateProfileOptions();
    }

    private static string TypedKey(ConnectionRoute route, SshAuthMethod auth, string? keyPath) =>
        $"{route.Type}|{route.Host}|{route.Port}|{route.Username}|{route.AuthMethod}|{route.PrivateKeyPath}|{route.Command}|{auth}|{keyPath}";

    private SshConnectionInfo? _submitted;

    // The server and the encoding of the lost tab that this form is to connect again.
    private (string Host, int Port, string Username, string Encoding)? _reconnected;

    private async Task InvokeConnectRequestedAsync(SshConnectionInfo info, bool saveOnly)
    {
        _connectInFlight = true;
        _submitted = info;
        UpdateOneTimeBastionControls();
        ConnectButton.IsEnabled = false;
        SavedBastionCombo.IsEnabled = false;
        SaveBastionButton.IsEnabled = false;
        var preserveForm = CanSaveEdit;
        var idleContent = ConnectButton.Content;
        ConnectButton.Content = Loc.T("연결 중…", "Connecting…");
        Exception? callbackError = null;

        try
        {
            if (CanSaveEdit)
            {
                if (SaveEdit is null || !await SaveEdit(info) || !ReferenceEquals(info, _submitted)) return;
                preserveForm = false;
                // The edit was committed before any network operation. Don't write it again.
                info.SaveProfile = false;
                RememberConnected(info);
                if (saveOnly)
                {
                    SavedWithoutConnecting?.Invoke();
                    return;
                }
            }
            if (ConnectRequested is { } callbacks)
            {
                foreach (HomeConnectRequestedEventHandler callback in callbacks.GetInvocationList())
                    await callback(this, info);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
        {
            callbackError = error;
            System.Diagnostics.Debug.WriteLine(
                $"Quick Connect callback failed: {error.GetType().Name}");
        }
        finally
        {
            // The callback owns the connection attempt and may clear these values itself.
            // Clear them again here so an absent or faulted callback cannot extend the
            // lifetime of secrets held by the transient connection request.
            info.ClearTransientSecrets();
            if (!preserveForm && ReferenceEquals(_submitted, info)) ClearTransientSecrets();

            ConnectButton.Content = idleContent;
            ConnectButton.IsEnabled = true;
            SavedBastionCombo.IsEnabled = true;
            SaveBastionButton.IsEnabled = !_savingBastion;
            _connectInFlight = false;
            UpdateOneTimeBastionControls();
        }

        // PasswordChanged clears stale validation text. Publish the callback error only
        // after secret boxes have been cleared so that the actionable message remains.
        if (callbackError is not null)
        {
            ShowFormError(
                HostBox,
                "연결을 시작하지 못했습니다. 입력을 확인하고 다시 시도하세요.",
                "Could not start the connection. Review the inputs and try again.");
        }
    }

    private void ShowFormError(Control target, string korean, string english)
    {
        SettingsSaveStatusText.Text = Loc.T(korean, english);
        SettingsSaveStatusText.Visibility = Visibility.Visible;
        target.Focus(FocusState.Programmatic);
    }

    private void ClearFormStatus()
    {
        if (SettingsSaveStatusText is null)
            return;

        SettingsSaveStatusText.Text = "";
        SettingsSaveStatusText.Visibility = Visibility.Collapsed;
    }

    private void SelectEnvironment(string? environment)
    {
        var desired = string.IsNullOrWhiteSpace(environment) ? "Unclassified" : environment;
        EnvironmentCombo.SelectedItem = EnvironmentCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, desired, StringComparison.OrdinalIgnoreCase))
            ?? EnvironmentCombo.Items[0];
    }

    private void PersistSettings()
    {
        var result = SettingsService.Save();
        if (result.Succeeded)
        {
            SettingsSaveStatusText.Visibility = Visibility.Collapsed;
            return;
        }

        SettingsSaveStatusText.Text = Loc.T(
            "설정을 저장하지 못했습니다. 연결은 계속할 수 있습니다.",
            "Settings could not be saved. You can still connect.");
        SettingsSaveStatusText.Visibility = Visibility.Visible;
        System.Diagnostics.Debug.WriteLine($"Settings save failed: {result.Error}");
    }
}
