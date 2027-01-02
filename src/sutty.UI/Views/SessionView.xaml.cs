using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Plugins;
using sutty.Core.Diagnostics;
using sutty.Core.Commands;
using sutty.Core.Models;
using sutty.Core.Routing;
using sutty.Core.Sessions;
using sutty.Core.Sftp;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.Controls;
using sutty.UI.Helpers;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views
{
    /// <summary>
    /// 탭 하나에 대응하는 세션 화면 (Deep Field 리디자인).
    /// - Persistent ShellStream PTY + bounded VT screen buffer, always visible.
    /// - Structured commands are hosted separately in the workspace's tool panel.
    /// - 헤더는 로컬 탭과 같은 한 줄이고, 연결 정보와 작업 기록은 그 줄의 오른쪽 클릭 메뉴에 있다
    /// </summary>
    public sealed partial class SessionView : UserControl
    {
        public ISshSession Session { get; }
        public ObservableCollection<CommandCell> Cells { get; } = [];
        public string WorkingDirectory => _cwd;

        /// <summary>
        /// Raised when Sutty explicitly changes the REPL working directory. Commands typed
        /// directly inside the PTY are intentionally not guessed or parsed.
        /// </summary>
        public event EventHandler<string>? WorkingDirectoryChanged;

        /// <summary>Raised when xterm consumes an application-level shortcut.</summary>
        public event EventHandler<TerminalAppShortcutRequest>? AppShortcutRequested;

        /// <summary>
        /// Raised only after the user explicitly requests a new connection attempt for a
        /// failed or disconnected session. The owning window creates a new session rather
        /// than replaying commands inside this one.
        /// </summary>
        public event EventHandler? ReconnectRequested;
        internal Action? OpenAssistant { get; set; }
        internal TerminalRendererControl ChatTerminal => TerminalSurface;
        internal InteractiveLaunch? LaunchStartup { get; init; }
        private void AiAssistant_Click(object sender, RoutedEventArgs e) => OpenAssistant?.Invoke();

        /// <summary>
        /// True when a persistent PTY is already running. Files navigation never injects
        /// input because the foreground program may be vim, top, a database console, or TUI.
        /// </summary>
        public bool HasOpenInteractiveTerminal => Session.TerminalState == TerminalState.Open;

        /// <summary>A shell was open in this tab, so it can hold output worth keeping.</summary>
        internal bool HadShell => !_shellLifetime.CanStartAutomatically;

        /// <summary>
        /// The state to show. A server can end the shell, for example after an idle limit, and leave the
        /// SSH connection open. For the user this tab is disconnected then.
        /// </summary>
        internal SessionState ShownState => _connectionCancelled || (Session.State == SessionState.Connected && _shellLifetime.HasEnded)
            ? SessionState.Disconnected : Session.State;

        /// <summary>Set by the tab owner. Call it after the connection got a saved name.</summary>
        internal Action? RefreshTabIdentity { get; set; }

        private readonly string _prompt;
        private static readonly TimeSpan TerminalOpenWaitTimeout = TimeSpan.FromSeconds(30);
        private readonly SemaphoreSlim _commandGate = new(1, 1);
        private readonly CancellationTokenSource _lifetimeCancellation = new();
        private readonly CancellationToken _lifetimeToken;
        private readonly ShellTabLifetimePolicy _shellLifetime = new();
        private readonly CommandSuggestionEngine _suggestionEngine = new();
        private readonly List<string> _commandHistory = [];
        private IReadOnlyList<string> _savedCommandSuggestions = [];
        private string? _activeSuggestion;
        // R16: how this one session's text is read and written. Null is UTF-8. Decoding keeps
        // half a character between chunks, so it only happens under _textEncodingGate.
        private readonly object _textEncodingGate = new();
        private TerminalTextEncoding? _textEncoding;
        private string _encodingName = TerminalTextEncoding.Utf8;
        private int _cellIndex;
        private string _cwd = "~"; // 현재 원격 작업 디렉터리 (cd로 갱신)
        private int _detached;
        private bool IsDetached => Volatile.Read(ref _detached) != 0;
        private bool _terminalResizeInProgress;
        private bool _reconnectPending;
        private long _workingDirectoryRequestVersion;
        private TerminalSize _requestedTerminalSize = new(120, 40, 0, 0);

        private bool _wasConnected;

        public SessionView(ISshSession session)
        {
            Session = session;
            _lifetimeToken = _lifetimeCancellation.Token;
            _shellLifetime.ObserveTerminal(session.TerminalState);
            var user = string.IsNullOrWhiteSpace(session.Info.Username) ? "root" : session.Info.Username;
            _prompt = $"{user}@{session.Info.Host}";
            InitializeComponent();
            TerminalSurface.ShellOpen = () => !IsDetached && Session.State == SessionState.Connected && HasOpenInteractiveTerminal;

            ReloadSavedCommandSuggestions();

            ApplyTerminalSettings();
            ActualThemeChanged += SessionView_ActualThemeChanged;

            TitleText.Text = $"SSH · {user}@{SshRouteDisplay.FormatEndpoint(Session.Info.Host, Session.Info.Port)}";
            UpdateRouteDisplay();
            UpdatePrompt();

            // StateChanged는 백그라운드 스레드에서 올 수 있으므로 UI 스레드로 마샬링
            Session.StateChanged += OnStateChanged;
            Session.TerminalStateChanged += OnTerminalStateChanged;
            Session.TerminalDataArriving += OnTerminalDataArriving;
            Session.TerminalDataReceived += OnTerminalDataReceived;
            TerminalSurface.InputReceived += (_, data) => _ = SendTerminalBytesAsync(data);
            TerminalSurface.InputNotRepresentable += (_, name) =>
                TerminalEncodingMenu.ShowNotSent(EncodingButton, name);
            TerminalEncodingMenu.Attach(EncodingButton, () => _encodingName, SetTerminalEncoding);
            // A new session starts with the setting, a reconnected one with what its last tab had.
            // Later changes of the setting leave it alone.
            SetTerminalEncoding(session.Info.TerminalEncoding ?? SettingsService.Current.TerminalEncoding);
            TerminalSurface.AppShortcutRequested += (_, request) =>
                AppShortcutRequested?.Invoke(this, request);
            TerminalSurface.TerminalSizeChanged += TerminalSurface_TerminalSizeChanged;
            TerminalSurface.RecordingStopped += (_, _) => SetTranscriptState(false, true);
            // The shell's own title carries its directory. A title without one clears the label.
            TerminalSurface.TitlePathChanged += (_, path) =>
                EndpointLine.ShowPath(HasOpenInteractiveTerminal ? path : "");
            TerminalSurface.ScreenCopyCompleted += (_, result) =>
                ClipboardHelper.ShowScreenCopyResult(CopyScreenButton, result);
            TerminalSurface.RendererReady += (_, _) =>
            {
                if (LaunchStartup is null || IsDetached) return;
                LaunchStartup.RendererReady();
                _ = EnsureTerminalStartedAsync();
            };
            TerminalSurface.RendererFailed += (_, message) =>
            {
                LaunchStartup?.FailTerminal();
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsDetached) return;
                    SetTranscriptState(false, false);
                    _transcriptAvailable = false;
                    UpdateTranscriptItems();
                    TerminalStatusText.Text = Loc.T("터미널 렌더러 오류", "Terminal renderer error");
                    ToolTipService.SetToolTip(TerminalStatusText, message);
                });
            };
            ApplyState(Session.State, initial: true);
            UpdateTerminalStatus(Session.TerminalState);
        }

        /// <summary>Stop UI callbacks at tab closure, before asynchronous transport cleanup.</summary>
        internal void Detach()
        {
            if (Interlocked.Exchange(ref _detached, 1) != 0)
                return;

            OpenAssistant = null;
            RefreshTabIdentity = null;
            Session.StateChanged -= OnStateChanged;
            Session.TerminalStateChanged -= OnTerminalStateChanged;
            Session.TerminalDataArriving -= OnTerminalDataArriving;
            Session.TerminalDataReceived -= OnTerminalDataReceived;
            ActualThemeChanged -= SessionView_ActualThemeChanged;
            TerminalSurface.Loaded -= TerminalSurface_Loaded;
            TerminalSurface.TerminalSizeChanged -= TerminalSurface_TerminalSizeChanged;
            Interlocked.Increment(ref _workingDirectoryRequestVersion);
            WorkingDirectoryChanged = null;
            AppShortcutRequested = null;
            ReconnectRequested = null;
            TerminalSurface.Close();
            try { _lifetimeCancellation.Cancel(); }
            catch (Exception error)
            {
                Debug.WriteLine($"Session view cancellation failed: {error.GetType().Name}");
            }
            finally { _lifetimeCancellation.Dispose(); }
        }

        private void SessionView_ActualThemeChanged(FrameworkElement sender, object args)
        {
            if (IsDetached) return;
            UpdateStatusPill(ShownState);
        }

        /// <summary>Apply terminal-related settings to this already-open session.</summary>
        public void ApplyTerminalSettings()
        {
            if (IsDetached) return;
            var settings = SettingsService.Current;
            var familyName = string.IsNullOrWhiteSpace(settings.TerminalFontFamily)
                ? "Cascadia Mono"
                : settings.TerminalFontFamily.Trim();
            var family = new FontFamily($"{familyName}, Consolas");
            var size = Math.Clamp(settings.TerminalFontSize, 8, 32);

            CellsList.FontFamily = family;
            CellsList.FontSize = size;
            CommandBox.FontFamily = family;
            CommandBox.FontSize = size;
            TerminalSurface.ApplyCurrentSettings();
            InputPrompt.FontFamily = family;
            InputPrompt.FontSize = size;
            Controls.TerminalHighlight.Refresh(CellsList);
            UpdateCommandSuggestion();

            if (Session.State == SessionState.Connected && TerminalSurface.IsLoaded)
                _ = EnsureTerminalStartedAsync();
        }

        /// <summary>Refresh one-time localized bindings without recreating the session.</summary>
        public void RefreshLanguage()
        {
            if (IsDetached) return;
            Bindings.Update();
            TerminalEncodingMenu.RefreshLanguage(EncodingButton);
            UpdateRouteDisplay();
            UpdateTerminalStatus(Session.TerminalState);
            UpdateConnectionInfo(Session.State);
            UpdateTranscriptItems();
            if (ConnectionIssue.Visibility == Visibility.Visible) UpdateIssueText();
            SetReconnectPending(_reconnectPending);
        }

        /// <summary>
        /// Transfers the structured runner to the workspace's adjacent tool panel once.
        /// It stays bound to this session while the PTY remains mounted in this view.
        /// </summary>
        internal FrameworkElement TakeCommandRunner()
        {
            SessionLayout.Children.Remove(CommandRunnerPane);
            CommandRunnerPane.Visibility = Visibility.Visible;
            return CommandRunnerPane;
        }

        public void FocusCommandRunner()
        {
            if (IsDetached) return;
            ScrollToBottom();
            CommandBox.Focus(FocusState.Programmatic);
        }

        public void FocusTerminal()
        {
            if (IsDetached) return;
            // WinUI can put the terminal on screen before it dispatches Loaded. Waiting for that
            // would leave the next key on the tab header (#172).
            if (Session.State == SessionState.Connected &&
                (TerminalSurface.IsLoaded || TerminalSurface is { XamlRoot: not null, ActualWidth: > 0 }))
            {
                if (TerminalSurface.IsLoaded) _ = EnsureTerminalStartedAsync();
                TerminalSurface.FocusTerminal();
            }
        }

        // ── 세션 상태 ──

        private void OnStateChanged(object? sender, SessionState state)
        {
            LaunchStartup?.ObserveSession(state);
            if (!IsDetached) DispatcherQueue.TryEnqueue(() => ApplyState(state));
        }

        private void OnTerminalStateChanged(object? sender, TerminalState state)
        {
            if (IsDetached) return;
            LaunchStartup?.ObserveTerminal(state);
            _shellLifetime.ObserveTerminal(state);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsDetached) return;
                UpdateTerminalStatus(state);
                UpdateStatusPill(ShownState);
                UpdateReconnectAction(ShownState);
                if (state is TerminalState.Closed or TerminalState.Failed && Session.TerminalState == state)
                    TerminalSurface.ShellEnded();
                else if (state == TerminalState.Open)
                    TerminalSurface.FocusOnReady();
            });
        }

        private void OnTerminalDataArriving(object? sender, EventArgs e) => TerminalSurface.WaitForRoom();

        private void OnTerminalDataReceived(object? sender, TerminalDataReceivedEventArgs e)
        {
            if (IsDetached) return;
            var data = e.Data;
            // Text of a server that does not write UTF-8 becomes UTF-8 here, as it arrives.
            // So what arrived before the encoding was changed keeps how it was read.
            lock (_textEncodingGate)
            {
                if (_textEncoding is { } encoding) data = encoding.Decode(data.Span);
            }
            TerminalSurface.Write(data);
        }

        /// <summary>
        /// Changes the encoding of this session only, without reconnecting. It applies to what
        /// arrives and what is typed from now on; the screen and scrollback stay as they are.
        /// </summary>
        internal string EncodingName => _encodingName;

        private void SetTerminalEncoding(string? name)
        {
            name = TerminalTextEncoding.Normalize(name);
            var encoding = name == TerminalTextEncoding.Utf8 ? null : new TerminalTextEncoding(name);
            // A new instance: half a character of the old encoding is not read on in the new one.
            lock (_textEncodingGate)
                _textEncoding = encoding;
            TerminalSurface.InputEncoding = encoding;
            _encodingName = name;
            EncodingButton.Content = name;
        }

        /// <summary>For a new shell: clears the screen and forgets half a character of the last one.</summary>
        private void ResetTerminal()
        {
            lock (_textEncodingGate)
                _textEncoding?.Reset();
            TerminalSurface.Reset();
        }

        private void UpdateTerminalStatus(TerminalState state)
        {
            TerminalSurface.SetSuggestionShell(state == TerminalState.Open && Session.State == SessionState.Connected
                ? "unix" : null);
            // A closed or reconnecting shell has no known directory: clear the old one.
            if (state != TerminalState.Open) EndpointLine.ShowPath("");
            var (label, resourceKey) = state switch
            {
                TerminalState.Opening => (Loc.T("터미널 여는 중", "Opening terminal"), "StatusAmber"),
                TerminalState.Open when Session.SupportsTerminalResize =>
                    ($"PTY {_requestedTerminalSize.Columns}×{_requestedTerminalSize.Rows}", "StatusGreen"),
                TerminalState.Open =>
                    ($"PTY {_requestedTerminalSize.Columns}×{_requestedTerminalSize.Rows} · {Loc.T("고정 크기", "fixed size")}", "StatusGreen"),
                TerminalState.Failed =>
                    (Loc.T("터미널 오류", "Terminal error"), "StatusRed"),
                _ => (Loc.T("터미널 닫힘", "Terminal closed"), "TextMuted"),
            };

            TerminalStatusText.Text = label;
            TerminalStatusText.Foreground = ThemeResources.Brush(this, resourceKey);
            ToolTipService.SetToolTip(
                TerminalStatusText,
                state == TerminalState.Failed
                    ? Session.LastTerminalError ?? Loc.T("알 수 없는 오류", "Unknown error")
                    : !Session.SupportsTerminalResize && state == TerminalState.Open
                        ? Loc.T(
                            "현재 SSH 엔진에서는 실행 중 PTY 크기 변경을 사용할 수 없습니다.",
                            "Runtime PTY resize is unavailable in the active SSH engine.")
                        : null);
        }

        internal (string Label, string ResourceKey) GetStatus(SessionState state) => state switch
        {
            SessionState.Connecting => ("STARTING", "StatusAmber"),
            SessionState.Connected => ("RUNNING", "StatusGreen"),
            SessionState.Disconnecting => ("DISCONNECTING", "StatusAmber"),
            SessionState.Disconnected => ("DISCONNECTED", "StatusIdle"),
            SessionState.Failed => (HadShell ? "DISCONNECTED" : "FAILED", "StatusRed"),
            _ => ("READY", "StatusIdle"),
        };

        private void UpdateStatusPill(SessionState state)
        {
            var (label, resourceKey) = GetStatus(state);
            var foreground = ThemeResources.Brush(this, resourceKey);

            StatusPillText.Text = label;
            ToolTipService.SetToolTip(StatusPill, state == SessionState.Failed && !string.IsNullOrWhiteSpace(Session.LastError)
                ? $"{label} · {Session.LastError}" : label);
            StatusPillText.Foreground = foreground;
            StatusPill.Background = ThemeResources.Brush(this, resourceKey + "Bg");
            FitHeader(SessionLayout.ActualWidth);
        }

        private void UpdateConnectionInfo(SessionState state)
        {
            var negotiated = Session.NegotiatedInfo;
            var available = state == SessionState.Connected && negotiated is not null;
            ConnectionInfoItem.IsEnabled = available || IsBastionRoute;
            CopyConnectionInfoButton.IsEnabled = available;
            ConnectionInfoTextBox.Text = negotiated is null
                ? Loc.T(
                    "SSH 연결이 완료되면 협상 정보를 확인할 수 있습니다.",
                    "Negotiated information is available after the SSH connection completes.")
                : FormatConnectionInfo(negotiated);
            CopyConnectionInfoStatus.Visibility = Visibility.Collapsed;
        }

        private bool IsBastionRoute => Session.Info.Route?.Type == ConnectionRouteType.SshJump;

        private void UpdateRouteDisplay()
        {
            RouteDetailsPanel.Visibility = IsBastionRoute ? Visibility.Visible : Visibility.Collapsed;
            RouteDetailsText.Text = IsBastionRoute
                ? SshRouteDisplay.FormatPath(Session.Info, Loc.T("내 PC", "This PC"))
                : "";
            // The name is in the tab and in this tooltip. The line keeps its width for the directory.
            var route = IsBastionRoute
                ? $"{Loc.T("Bastion · 베타", "Bastion · Beta")}: {RouteDetailsText.Text}"
                : Session.Info.Route?.DisplayName ?? Session.CorrelationContext.RouteType.ToString().ToUpperInvariant();
            ToolTipService.SetToolTip(TitleText, $"{TitleText.Text} · {Session.Info.Title}\n{route}\n" +
                $"route={Session.CorrelationContext.RouteId} · correlation={Session.CorrelationContext.CorrelationId}");
        }

        private void ConnectionInfo_Click(object sender, RoutedEventArgs e)
        {
            if (!IsDetached) FlyoutBase.ShowAttachedFlyout(SessionHeader);
        }

        private void ConnectionInfoFlyout_Opening(object sender, object e)
        {
            var availableWidth = Math.Min(ActualWidth, XamlRoot?.Size.Width ?? ActualWidth);
            ConnectionInfoPanel.Width = Math.Clamp(availableWidth - 48, 120, 420);
        }

        private void SessionLayout_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            FitHeader(e.NewSize.Width);
            FitConnectionIssue();
        }

        private void FitConnectionIssue()
        {
            if (ConnectionIssue.Visibility != Visibility.Visible) return;
            // The compact bottom panel leaves just 240 DIP for the reason and actions.
            var compact = !_connectionCancelled && SessionLayout.ActualHeight - SessionHeader.ActualHeight < 320;
            ConnectionIssue.Padding = compact ? new Thickness(18, 4, 18, 4) : new Thickness(18);
            IssueContent.Spacing = compact ? 5 : 12;
            IssueChecks.Padding = compact ? new Thickness(10, 6, 10, 6) : new Thickness(14);
            IssueChecks.Margin = compact ? new Thickness(0) : new Thickness(0, 9, 0, 4);
        }

        /// <summary>
        /// A narrow split keeps the address, the encoding and the buttons, and the tab's dot shows that all is well.
        /// A lost or failed connection is always written out beside Reconnect. The rest makes way for it, down to
        /// the narrowest split.
        /// </summary>
        private void FitHeader(double width)
        {
            static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

            var lost = ShownState is SessionState.Disconnected or SessionState.Failed;
            StatusPill.Visibility = When(lost || width >= 460);
            StatusPill.MaxWidth = width >= 360 ? 180 : 84;
            TerminalStatusText.Visibility = When(!_connectionCancelled && width >= (lost ? 460 : 360));
            EncodingButton.Visibility = When(!lost || width >= 400);
            HeaderIcon.Visibility = When(!lost || width >= 360);
        }

        private static string FormatConnectionInfo(SshNegotiatedConnectionInfo info)
        {
            var missing = Loc.T("표시되지 않음", "Not reported");
            string Value(string? value) => string.IsNullOrWhiteSpace(value) ? missing : value;

            return string.Join(Environment.NewLine,
                $"{Loc.T("서버 식별", "Server identification")}: {Value(info.ServerVersion)}",
                $"{Loc.T("클라이언트 식별", "Client identification")}: {Value(info.ClientVersion)}",
                $"KEX: {Value(info.KeyExchangeAlgorithm)}",
                $"{Loc.T("호스트 키 알고리즘", "Host-key algorithm")}: {Value(info.HostKeyAlgorithm)}",
                $"{Loc.T("호스트 키 지문", "Host-key fingerprint")}: {Value(info.HostKeySha256Fingerprint)}",
                $"{Loc.T("암호화 (클라이언트 → 서버)", "Cipher (client → server)")}: {Value(info.ClientToServerCipher)}",
                $"{Loc.T("암호화 (서버 → 클라이언트)", "Cipher (server → client)")}: {Value(info.ServerToClientCipher)}",
                $"MAC ({Loc.T("클라이언트 → 서버", "client → server")}): {Value(info.ClientToServerMac)}",
                $"MAC ({Loc.T("서버 → 클라이언트", "server → client")}): {Value(info.ServerToClientMac)}",
                $"{Loc.T("압축 (클라이언트 → 서버)", "Compression (client → server)")}: {Value(info.ClientToServerCompression)}",
                $"{Loc.T("압축 (서버 → 클라이언트)", "Compression (server → client)")}: {Value(info.ServerToClientCompression)}");
        }

        private void CopyConnectionInfo_Click(object sender, RoutedEventArgs e)
        {
            var copied = ClipboardHelper.CopyText(ConnectionInfoTextBox.Text);
            CopyConnectionInfoStatus.Text = copied
                ? Loc.T("복사됨", "Copied")
                : Loc.T("클립보드에 복사할 수 없습니다.", "Could not copy to the clipboard.");
            CopyConnectionInfoStatus.Foreground = ThemeResources.Brush(
                this,
                copied ? "AccentTeal" : "StatusRed");
            CopyConnectionInfoStatus.Visibility = Visibility.Visible;
            var peer = FrameworkElementAutomationPeer.FromElement(CopyConnectionInfoStatus) ??
                FrameworkElementAutomationPeer.CreatePeerForElement(CopyConnectionInfoStatus);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private void ApplyState(SessionState state, bool initial = false)
        {
            if (IsDetached) return;
            TerminalSurface.SetConnecting(state == SessionState.Connecting);
            if (state is SessionState.Disconnecting or SessionState.Disconnected or SessionState.Failed)
                TerminalSurface.ShellEnded();
            var info = Session.Info;

            if (state == SessionState.Connected) _wasConnected = true;

            UpdateStatusPill(ShownState);
            UpdateConnectionInfo(state);
            UpdateReconnectAction(ShownState);

            var connected = state == SessionState.Connected;
            TerminalSurface.SetSuggestionShell(connected && HasOpenInteractiveTerminal ? "unix" : null);
            CommandBox.IsEnabled = connected;
            RunButton.IsEnabled = connected;
            // An ended shell takes no input, but its output can still be read, searched and copied.
            TerminalSurface.IsEnabled = connected || _wasConnected;

            if (initial) return;

            switch (state)
            {
                case SessionState.Connecting:
                    AddSystemCell($"Connecting to {info.Host}:{info.Port} as {_prompt} ...");
                    break;

                case SessionState.Connected:
                    AddSystemCell("Connected.");
                    if (TerminalSurface.IsLoaded)
                    {
                        _ = EnsureTerminalStartedAsync();
                        TerminalSurface.FocusWhenShown();
                    }
                    break;

                case SessionState.Disconnecting:
                    AddSystemCell("Disconnecting ...");
                    break;

                case SessionState.Disconnected:
                    AddSystemCell($"Connection to {info.Host} closed.");
                    break;

                case SessionState.Failed:
                    AddSystemCell($"Connection failed: {Session.LastError ?? "unknown error"}");
                    if (_wasConnected)
                        TerminalSurface.Write(Encoding.UTF8.GetBytes(Loc.T(
                            "\r\n\x1b[0m[sutty: 서버와의 연결이 끊겼습니다. 재연결을 누르면 새 셸을 엽니다.]\r\n",
                            "\r\n\x1b[0m[sutty: The connection to the server was lost. Reconnect opens a new shell.]\r\n")));
                    break;
            }
        }

        private bool _connectionCancelled;
        private bool _declinedKey;
        internal event Action? EditConnectionRequested;
        internal event Action? CloseRequested;
        internal event Action? OpenDiagnostics;
        internal Func<string>? SafeSummary { get; set; }

        internal void ShowConnectionIssue(bool cancelled, bool declinedKey)
        {
            if (IsDetached || HadShell) return;
            _connectionCancelled = cancelled;
            TerminalSurface.ShellEnded();
            _declinedKey = declinedKey;
            TerminalSurface.Visibility = Visibility.Collapsed;
            ConnectionIssue.Visibility = Visibility.Visible;
            FitHeader(ActualWidth);
            FitConnectionIssue();
            UpdateStatusPill(ShownState);
            UpdateReconnectAction(ShownState);
            UpdateIssueText();
        }

        private void UpdateIssueText()
        {
            var cancelled = _connectionCancelled;
            var details = cancelled ? Visibility.Collapsed : Visibility.Visible;
            var alignment = cancelled ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            CancelIcon.Visibility = IssueClose.Visibility = cancelled ? Visibility.Visible : Visibility.Collapsed;
            IssueTarget.Visibility = IssueChecks.Visibility = IssueLinks.Visibility = FailureIcon.Visibility = details;
            IssueEdit.Visibility = cancelled ? Visibility.Collapsed : IssueRetry.Visibility;
            IssueReason.TextAlignment = IssueTitle.TextAlignment = cancelled ? TextAlignment.Center : TextAlignment.Left;
            IssueActions.HorizontalAlignment = alignment;
            IssueLinks.Margin = IssueActions.Margin = IssueBody.Margin = new Thickness(cancelled ? 0 : 32, 0, 0, 0);
            if (cancelled)
            {
                IssueTitle.Text = Loc.T("연결을 취소했습니다", "Connection cancelled");
                IssueReason.Text = _declinedKey
                    ? Loc.T("서버 키를 신뢰하지 않아 접속하지 않았습니다.\n관리자에게 지문을 확인한 뒤 재연결하세요.",
                        "The server key was not trusted.\nVerify the fingerprint with the administrator before reconnecting.")
                    : Loc.T("필요할 때 다시 연결할 수 있습니다.", "You can reconnect when ready.");
                return;
            }

            var info = Session.Info;
            var diagnostic = Session.LastDiagnostic;
            IssueTitle.Text = string.IsNullOrWhiteSpace(info.DisplayName)
                ? Loc.T("서버에 연결하지 못했습니다", "Could not connect to the server")
                : Loc.T($"{info.Title}에 연결하지 못했습니다", $"Could not connect to {info.Title}");
            IssueTarget.Text = $"{info.Username}@{SshRouteDisplay.FormatEndpoint(info.Host, info.Port)}";
            IssueReason.Text = diagnostic?.ErrorCode switch
            {
                ConnectionDiagnosticErrorCodes.TcpConnectionRefused => Loc.T("서버가 연결을 거부했습니다.", "The server refused the connection."),
                ConnectionDiagnosticErrorCodes.DnsLookupFailed => Loc.T("서버 주소를 찾지 못했습니다.", "The server address could not be resolved."),
                ConnectionDiagnosticErrorCodes.TcpTimedOut => Loc.T("서버 응답 시간이 초과됐습니다.", "The connection timed out."),
                ConnectionDiagnosticErrorCodes.TcpUnreachable => Loc.T("서버에 도달할 수 없습니다.", "The server is unreachable."),
                ConnectionDiagnosticErrorCodes.AuthenticationFailed => Loc.T("SSH 인증에 실패했습니다.", "SSH authentication failed."),
                ConnectionDiagnosticErrorCodes.HostKeyChanged => Loc.T("서버의 호스트 키가 변경되었습니다.", "The server host key has changed."),
                ConnectionDiagnosticErrorCodes.HostKeyRejected => Loc.T("호스트 키를 검증하지 못했습니다.", "Host key verification failed."),
                ConnectionDiagnosticErrorCodes.AuthenticationKeyFileMissing => Loc.T("개인 키 파일을 찾지 못했습니다.", "The private key file could not be found."),
                ConnectionDiagnosticErrorCodes.AuthenticationKeyFileDenied => Loc.T("개인 키 파일을 읽을 권한이 없습니다.", "Access to the private key file was denied."),
                _ => diagnostic is null ? Loc.T("원인을 확인할 수 없습니다.", "The cause is unknown.")
                    : Loc.T($"{MainWindow.LocalizeDiagnosticStage(diagnostic.Stage)} 단계에서 실패했습니다.",
                        $"Failed at the {MainWindow.LocalizeDiagnosticStage(diagnostic.Stage)} stage."),
            };
            IssueAdvice.Text = diagnostic?.ErrorCode == ConnectionDiagnosticErrorCodes.TcpConnectionRefused
                ? Loc.T($"1. 포트 번호가 {info.Port}인가요?\n2. 서버에서 SSH 서비스가 켜져 있나요?\n3. 방화벽이나 VPN이 막고 있지 않나요?",
                    $"1. Is port {info.Port} correct?\n2. Is SSH running on the server?\n3. Is a firewall or VPN blocking access?")
                : diagnostic is null ? Loc.T("주소와 포트, 상세 로그를 확인하세요.", "Check the address, port and detailed logs.")
                    : Loc.T(diagnostic.UserActionKo, diagnostic.UserActionEn);
        }

        private void IssueEdit_Click(object sender, RoutedEventArgs e) => EditConnectionRequested?.Invoke();
        private void IssueClose_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
        private void IssueLogs_Click(object sender, RoutedEventArgs e) => OpenDiagnostics?.Invoke();
        private async void IssueCopy_Click(object sender, RoutedEventArgs e)
        {
            if (SafeSummary is null || !IssueCopy.IsEnabled) return;
            IssueCopy.IsEnabled = false;
            IssueCopy.Content = ClipboardHelper.CopyText(SafeSummary())
                ? Loc.T("복사됨", "Copied") : Loc.T("복사 실패", "Copy failed");
            await Task.Delay(1500);
            IssueCopy.Content = Loc.T("개인정보를 뺀 요약 복사", "Copy safe summary");
            IssueCopy.IsEnabled = true;
        }

        public void SetReconnectPending(bool pending)
        {
            _reconnectPending = pending;
            IssueRetry.Content = ReconnectButton.Content = pending
                ? Loc.T("재연결 중…", "Reconnecting…")
                : Loc.T("재연결", "Reconnect");
            UpdateReconnectAction(ShownState);
        }

        private void UpdateReconnectAction(SessionState state)
        {
            var available = ReconnectPolicy.GetDisposition(state, Session.Info) !=
                            ReconnectDisposition.Unavailable;
            ReconnectButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            ReconnectButton.IsEnabled = IssueRetry.IsEnabled = available && !_reconnectPending;
            IssueRetry.Visibility = ReconnectButton.Visibility;
        }

        private void ReconnectButton_Click(object sender, RoutedEventArgs e) => RequestReconnect();

        /// <summary>Asks for a reconnect, as the button does. Ignored while one is pending or unavailable.</summary>
        internal void RequestReconnect()
        {
            if (_reconnectPending ||
                ReconnectPolicy.GetDisposition(ShownState, Session.Info) ==
                ReconnectDisposition.Unavailable)
            {
                return;
            }

            ReconnectRequested?.Invoke(this, EventArgs.Empty);
        }

        // ── 셀 실행 ──

        private void AddSystemCell(string message)
        {
            if (IsDetached) return;
            Cells.Add(new CommandCell { Output = message });
            ScrollToBottom();
        }

        internal async Task SendCommandLineAsync(string command, CancellationToken cancellationToken)
        {
            if (IsDetached || ShownState != SessionState.Connected || !HasOpenInteractiveTerminal)
                throw new InvalidOperationException(Loc.T(
                    "연결이 열려 있지 않아 명령을 보내지 않았습니다.",
                    "The connection is not open, so the command was not sent."));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken, cancellationToken);
            var bytes = TerminalCommandLine.Encode(command, _textEncoding);
            await Session.SendTerminalInputAsync(bytes, linked.Token);
        }

        /// <summary>Structured result used by Multi so exit failures cannot look successful.</summary>
        public Task<CommandExecutionResult> RunExternalCommandDetailedAsync(
            string command,
            CancellationToken cancellationToken = default)
            => RunCommandCoreAsync(command, cancellationToken);

        // 프롬프트에 항상 현재 경로를 보여준다: /var/www ❯
        private void UpdatePrompt()
            => InputPrompt.Text = $"{_cwd} ❯";

        /// <summary>
        /// Prepares a safely quoted POSIX cd command without opening a shell, probing a
        /// directory, writing terminal input, changing Commands cwd, or running a command.
        /// The workspace shows/copies this text; the user chooses when to paste and execute.
        /// </summary>
        public string PrepareDirectoryCommand(string remotePath)
            => TerminalDirectoryCommand.Prepare(remotePath);

        private static string ShellDirectoryArgument(string value)
            => value is "~" or "$HOME" ? value : QuotePosix(value);

        private static string QuotePosix(string value)
            => $"'{value.Replace("'", "'\"'\"'")}'";

        private async Task<string> RunCommandAsync(string command)
            => (await RunCommandCoreAsync(command)).CombinedOutput;

        private async Task<CommandExecutionResult> RunCommandCoreAsync(
            string command,
            CancellationToken cancellationToken = default)
        {
            if (IsDetached) return ClosedCommandResult(command);
            RememberCommand(command);
            // As it is now, also if the tab gets another encoding while the command waits for its turn.
            var encoding = _encodingName;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, _lifetimeToken);
            try { await _commandGate.WaitAsync(cancellation.Token); }
            catch (OperationCanceledException) when (IsDetached) { return ClosedCommandResult(command); }
            try
            {
                return await RunCommandCoreLockedAsync(command, encoding, cancellation.Token);
            }
            finally
            {
                _commandGate.Release();
            }
        }

        private async Task<CommandExecutionResult> RunCommandCoreLockedAsync(
            string command,
            string encoding,
            CancellationToken cancellationToken)
        {
            if (IsDetached) return ClosedCommandResult(command);
            if (Session.State != SessionState.Connected)
            {
                var message = Loc.T("연결되어 있지 않습니다.", "Not connected.");
                AddSystemCell(message);
                return new CommandExecutionResult(
                    command, "", message, null, null,
                    DateTimeOffset.UtcNow, TimeSpan.Zero);
            }

            var cell = new CommandCell
            {
                Command = command,
                Prompt = _prompt,
                Index = ++_cellIndex,
                IsRunning = true,
                StartedAt = DateTime.Now,
            };
            Cells.Add(cell);
            ScrollToBottom();

            var watch = Stopwatch.StartNew();
            CommandExecutionResult? result = null;
            try
            {
                // exec 채널은 명령마다 새로 열려 상태가 안 남으므로
                // cwd를 우리가 기억했다가 매 명령 앞에 cd를 붙여 준다
                string output;
                var trimmed = command.Trim();

                // cd 추적은 한 줄짜리 cd 명령일 때만 (멀티라인은 그대로 실행). 명령은 해석하지 않고
                // 셸이 그대로 실행하며, 성공했을 때 도착한 폴더만 읽는다
                if (TerminalDirectoryCommand.ChangesDirectory(trimmed))
                {
                    var requestVersion = Interlocked.Increment(ref _workingDirectoryRequestVersion);
                    var marker = $"__sutty_cwd_{Guid.NewGuid():N}__";
                    result = await Session.ExecuteCommandAsync(
                        TerminalDirectoryCommand.Follow(command, ShellDirectoryArgument(_cwd), marker),
                        cancellationToken, encoding);
                    output = result.StandardOutput;
                    var folder = TerminalDirectoryCommand.ReadFollowed(marker, ref output);
                    // A plain cd prints nothing. Show where it led.
                    result = result with { StandardOutput = output.Length == 0 && folder is not null ? folder : output };
                    output = result.CombinedOutput;
                    if (folder is not null && !IsDetached &&
                        Volatile.Read(ref _workingDirectoryRequestVersion) == requestVersion)
                    {
                        _cwd = folder;
                        UpdatePrompt();
                        WorkingDirectoryChanged?.Invoke(this, _cwd);
                    }
                }
                else
                {
                    result = await Session.ExecuteCommandAsync(
                        $"cd {ShellDirectoryArgument(_cwd)} 2>/dev/null || exit $?; {command}",
                        cancellationToken, encoding);
                    output = result.CombinedOutput;
                }

                result ??= new CommandExecutionResult(
                    command, output, "", 0, null, DateTimeOffset.UtcNow, watch.Elapsed);
            }
            catch (OperationCanceledException)
            {
                result = new CommandExecutionResult(
                    command, "", Loc.T("명령 실행이 취소되었습니다.", "Command cancelled."),
                    null, "CANCELLED", DateTimeOffset.UtcNow, watch.Elapsed);
            }
            catch (Exception ex)
            {
                result = new CommandExecutionResult(
                    command, "", $"error: {ex.Message}", null, null,
                    DateTimeOffset.UtcNow, watch.Elapsed);
            }
            finally
            {
                watch.Stop();
                result ??= new CommandExecutionResult(
                    command, "", Loc.T("명령 결과를 확인할 수 없습니다.", "Command result unavailable."),
                    null, null, DateTimeOffset.UtcNow, watch.Elapsed);
                if (!IsDetached)
                {
                    cell.StandardOutput = result.StandardOutput;
                    cell.StandardError = result.StandardError;
                    cell.ExitCode = result.ExitCode;
                    cell.Output = result.CombinedOutput.TrimEnd();
                    cell.IsRunning = false;
                    cell.TimeText = $"{cell.StartedAt:HH:mm:ss} · {FormatDuration(watch.ElapsedMilliseconds)}";
                }
            }

            ScrollToBottom();

            return result!;
        }

        private static CommandExecutionResult ClosedCommandResult(string command) => new(
            command, "", Loc.T("세션이 종료되었습니다.", "The session is closed."),
            null, "CANCELLED", DateTimeOffset.UtcNow, TimeSpan.Zero);

        private static string FormatDuration(long ms) =>
            ms < 1000 ? $"{ms}ms" : $"{ms / 1000.0:0.#}s";

        // WinUI TextBox는 줄구분자로 '\r'을 쓴다 — 검사/전송 전에 '\n'으로 통일
        private static string NormalizeNewlines(string text)
            => text.Replace("\r\n", "\n").Replace('\r', '\n');

        private async void CommandBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (TryAcceptCommandSuggestion(e))
                return;

            if (e.Key != Windows.System.VirtualKey.Enter) return;

            // Shift+Enter → 줄바꿈 (기본 동작에 맡긴다)
            var shiftDown = Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (shiftDown) return;

            // 커서가 있는 줄이 연속 문자로 끝나면(\ = bash, ` = PowerShell) Enter도 줄바꿈
            var caret = Math.Min(CommandBox.SelectionStart, CommandBox.Text.Length);
            var currentLine = NormalizeNewlines(CommandBox.Text[..caret]).Split('\n')[^1].TrimEnd();
            if (currentLine.EndsWith('\\') || currentLine.EndsWith('`')) return;

            // 그 외의 Enter → 실행 (Handled로 줄바꿈 삽입을 막는다)
            e.Handled = true;
            await RunFromInputAsync();
        }

        private async void Run_Click(object sender, RoutedEventArgs e)
            => await RunFromInputAsync();

        private async Task RunFromInputAsync()
        {
            if (IsDetached) return;
            var command = NormalizeNewlines(CommandBox.Text).Trim();
            if (command.Length == 0) return;

            CommandBox.Text = "";
            await RunCommandAsync(command);
        }

        private void CommandBox_TextChanged(object sender, TextChangedEventArgs e)
            => UpdateCommandSuggestion();

        private void CommandBox_GotFocus(object sender, RoutedEventArgs e)
            => RefreshSavedCommandSuggestions();

        public void RefreshSavedCommandSuggestions()
        {
            if (IsDetached) return;
            ReloadSavedCommandSuggestions();
            UpdateCommandSuggestion();
        }

        private void ReloadSavedCommandSuggestions()
        {
            try
            {
                _savedCommandSuggestions = sutty.Command.CommandStore.GetAll()
                    .Select(command => command.CommandText)
                    .Where(command => !string.IsNullOrWhiteSpace(command))
                    .ToArray();
            }
            catch (Exception error)
            {
                Debug.WriteLine($"Command suggestion source unavailable: {error.GetType().Name}");
            }
        }

        private void RememberCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return;

            _commandHistory.Add(NormalizeNewlines(command).Trim());
            if (_commandHistory.Count > 500)
                _commandHistory.RemoveRange(0, _commandHistory.Count - 500);
        }

        private void UpdateCommandSuggestion()
        {
            _activeSuggestion = null;
            if (!SettingsService.Current.EnableCommandSuggestions ||
                string.IsNullOrWhiteSpace(CommandBox.Text))
            {
                SuggestionPanel.Visibility = Visibility.Collapsed;
                return;
            }

            var input = NormalizeNewlines(CommandBox.Text);
            var suggestion = _suggestionEngine.Suggest(new CommandSuggestionRequest(
                input,
                _commandHistory,
                _savedCommandSuggestions));
            if (suggestion is null)
            {
                SuggestionPanel.Visibility = Visibility.Collapsed;
                return;
            }

            _activeSuggestion = suggestion.Text;
            SuggestionText.Text = suggestion.Text;
            SuggestionHint.Text = SettingsService.Current.AcceptSuggestionWithTab
                ? Loc.T("→ / Tab으로 적용", "Accept with → / Tab")
                : Loc.T("→로 적용", "Accept with →");
            SuggestionPanel.Visibility = Visibility.Visible;
        }

        private bool TryAcceptCommandSuggestion(KeyRoutedEventArgs e)
        {
            if (_activeSuggestion is null ||
                CommandBox.SelectionLength != 0 ||
                CommandBox.SelectionStart != CommandBox.Text.Length ||
                IsKeyDown(Windows.System.VirtualKey.Shift) ||
                IsKeyDown(Windows.System.VirtualKey.Control) ||
                IsKeyDown(Windows.System.VirtualKey.Menu))
            {
                return false;
            }

            var accepts = e.Key == Windows.System.VirtualKey.Right ||
                (e.Key == Windows.System.VirtualKey.Tab &&
                 SettingsService.Current.AcceptSuggestionWithTab);
            if (!accepts)
                return false;

            e.Handled = true;
            CommandBox.Text = _activeSuggestion;
            CommandBox.SelectionStart = CommandBox.Text.Length;
            return true;
        }

        private async void CommandRunner_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            // xterm owns terminal clipboard shortcuts so bracketed paste and selection are
            // handled in the renderer. This handler only serves native REPL controls.
            var controlDown = IsKeyDown(Windows.System.VirtualKey.Control);
            var shiftDown = IsKeyDown(Windows.System.VirtualKey.Shift);
            if (e.Key != Windows.System.VirtualKey.Insert || (!controlDown && !shiftDown))
                return;

            e.Handled = true;
            if (controlDown)
            {
                var focused = FocusManager.GetFocusedElement(XamlRoot);
                var selected = focused switch
                {
                    TextBox textBox => textBox.SelectedText,
                    TextBlock textBlock => textBlock.SelectedText,
                    _ => string.Empty,
                };
                ClipboardHelper.CopyText(selected);
                return;
            }

            var clipboardText = await ClipboardHelper.GetTextAsync();
            if (IsDetached || string.IsNullOrEmpty(clipboardText))
                return;

            ClipboardHelper.InsertAtSelection(CommandBox, clipboardText);
            CommandBox.Focus(FocusState.Programmatic);
        }

        // ── Interactive PTY input/output ──

        private async Task EnsureTerminalStartedAsync()
        {
            if (Session.Info.Mode == SessionMode.SftpOnly) return;
            if (LaunchStartup is { } launch &&
                (!TerminalSurface.IsRendererReady || launch.Completion.IsCompleted)) return;
            if (IsDetached || Session.State != SessionState.Connected ||
                Session.TerminalState == TerminalState.Open)
                return;

            if (Session.TerminalState == TerminalState.Opening)
            {
                await WaitForTerminalOpeningAsync();
                return;
            }

            if (!_shellLifetime.CanStartAutomatically) return;

            _requestedTerminalSize = TerminalSurface.ViewportSize;
            // Only here, before the new shell can send anything. The Opening notice is handled
            // later, when its first output can already be waiting for the page.
            ResetTerminal();

            try
            {
                var opened = _requestedTerminalSize;
                await Session.OpenTerminalAsync(opened, _lifetimeToken);
                // The page can report its real size while the shell is still opening.
                if (_requestedTerminalSize != opened && Session.SupportsTerminalResize)
                    _ = ResizeTerminalToLatestAsync();
            }
            catch (OperationCanceledException)
            {
                TerminalSurface.ShellEnded();
                // Session shutdown owns cancellation; state events update the badge.
            }
            catch (Exception ex)
            {
                TerminalSurface.ShellEnded();
                LaunchStartup?.FailTerminal();
                Debug.WriteLine($"Terminal open failed: {ex}");
                if (!IsDetached) UpdateTerminalStatus(Session.TerminalState);
            }
        }

        private async Task<bool> WaitForTerminalOpeningAsync()
        {
            if (IsDetached) return false;
            if (Session.TerminalState == TerminalState.Open)
                return true;
            if (Session.TerminalState != TerminalState.Opening)
                return false;

            var completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            void CompleteOnStableState(object? sender, TerminalState state)
            {
                if (state == TerminalState.Open)
                    completion.TrySetResult(true);
                else if (state is TerminalState.Closed or TerminalState.Failed)
                    completion.TrySetResult(false);
            }

            Session.TerminalStateChanged += CompleteOnStableState;
            try
            {
                // Close the subscribe/read race if the PTY completed just before the
                // handler was attached.
                var current = Session.TerminalState;
                if (current != TerminalState.Opening)
                    completion.TrySetResult(current == TerminalState.Open);

                var opened = await completion.Task.WaitAsync(TerminalOpenWaitTimeout, _lifetimeToken);
                return !IsDetached && opened;
            }
            catch (OperationCanceledException) when (IsDetached)
            {
                return false;
            }
            catch (TimeoutException)
            {
                return false;
            }
            finally
            {
                Session.TerminalStateChanged -= CompleteOnStableState;
            }
        }

        private async Task SendTerminalBytesAsync(byte[] bytes)
        {
            if (IsDetached || Session.TerminalState != TerminalState.Open || bytes.Length == 0)
                return;

            try
            {
                await Session.SendTerminalInputAsync(bytes, _lifetimeToken);
            }
            catch (OperationCanceledException)
            {
                // Disconnect cancellation is expected.
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Terminal input failed: {ex}");
                if (!IsDetached) UpdateTerminalStatus(Session.TerminalState);
            }
        }

        private void CopyScreen_Click(object sender, RoutedEventArgs e)
        {
            if (IsDetached) return;
            TerminalSurface.CopyVisibleScreen();
        }

        private void TerminalSurface_Loaded(object sender, RoutedEventArgs e)
        {
            if (IsDetached) return;
            _requestedTerminalSize = TerminalSurface.ViewportSize;

            if (Session.State == SessionState.Connected)
                _ = EnsureTerminalStartedAsync();
        }

        private void TerminalSurface_TerminalSizeChanged(object? sender, TerminalSize size)
        {
            if (IsDetached) return;
            _requestedTerminalSize = size.Clamp();
            UpdateTerminalStatus(Session.TerminalState);

            if (Session.TerminalState != TerminalState.Open || !Session.SupportsTerminalResize)
                return;

            // SizeChanged can fire in bursts while the splitter/window is dragged. Keep one
            // worker and coalesce pending events so the remote PTY finishes at the newest size.
            if (!_terminalResizeInProgress)
                _ = ResizeTerminalToLatestAsync();
        }

        private async Task ResizeTerminalToLatestAsync()
        {
            if (IsDetached || _terminalResizeInProgress)
                return;
            _terminalResizeInProgress = true;
            var refused = 0;

            try
            {
                while (!IsDetached && Session.TerminalState == TerminalState.Open)
                {
                    var pending = _requestedTerminalSize;
                    var applied = await Session.ResizeTerminalAsync(pending, _lifetimeToken);

                    if (IsDetached) break;

                    if (applied) UpdateTerminalStatus(Session.TerminalState);

                    // The remote side must end at the size on screen. A newer size
                    // that arrived meanwhile is sent next. A refused final size is
                    // retried a few times, briefly apart, then left alone.
                    if (applied)
                    {
                        refused = 0;
                        if (pending == _requestedTerminalSize) break;
                        continue;
                    }
                    if (++refused >= 4) break;
                    await Task.Delay(150, _lifetimeToken);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Terminal resize failed: {ex}");
            }
            finally
            {
                _terminalResizeInProgress = false;
            }
        }

        private static bool IsKeyDown(Windows.System.VirtualKey key)
            => Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(key)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        // 줄(명령/출력)의 내용을 아래 명령 입력줄로 가져온다 (바로 실행하진 않음)
        private void PasteCell_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not CommandCell cell)
                return;

            var text = (el.Tag as string == "output" ? cell.Output : cell.Command ?? "").Trim();
            if (text.Length == 0) return;

            CommandBox.Text = text;
            CommandBox.SelectionStart = text.Length; // 커서를 끝으로
            CommandBox.Focus(FocusState.Programmatic);
        }

        // ── 스크롤 ──

        private void ScrollToBottom()
        {
            if (!IsDetached && CommandRunnerPane.IsLoaded)
            {
                CellsScroll.UpdateLayout();
                CellsScroll.ChangeView(null, CellsScroll.ScrollableHeight, null, true);
            }
        }
    }
}
