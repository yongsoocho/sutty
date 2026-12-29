using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Plugins;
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
    /// - 헤더의 CONNECTED 필은 업타임을 실시간 카운트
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

        /// <summary>Set by the tab owner. Call it after the connection got a saved name.</summary>
        internal Action? RefreshTabIdentity { get; set; }

        private readonly string _prompt;
        private const int MaxTerminalBacklogBytes = 4 * 1024 * 1024;
        private const int MaxTerminalDrainBytes = 256 * 1024;
        private static readonly TimeSpan TerminalOpenWaitTimeout = TimeSpan.FromSeconds(30);
        private readonly object _terminalOutputGate = new();
        private readonly Queue<byte[]> _terminalOutputQueue = new();
        private readonly SemaphoreSlim _commandGate = new(1, 1);
        private readonly CancellationTokenSource _lifetimeCancellation = new();
        private readonly CancellationToken _lifetimeToken;
        private readonly ShellTabLifetimePolicy _shellLifetime = new();
        private readonly CommandSuggestionEngine _suggestionEngine = new();
        private readonly List<string> _commandHistory = [];
        private IReadOnlyList<string> _savedCommandSuggestions = [];
        private string? _activeSuggestion;
        private int _terminalQueuedBytes;
        private long _terminalDroppedBytes;
        private bool _terminalBacklogResetPending;
        // R16: how this one session's text is read and written. Null is UTF-8. Decoding keeps
        // half a character between chunks, so it only happens under _terminalOutputGate.
        private TerminalTextEncoding? _textEncoding;
        private string _encodingName = TerminalTextEncoding.Utf8;
        private int _cellIndex;
        private string _cwd = "~"; // 현재 원격 작업 디렉터리 (cd로 갱신)
        private int _terminalDrainQueued;
        private int _detached;
        private bool IsDetached => Volatile.Read(ref _detached) != 0;
        private bool _terminalResizeInProgress;
        private bool _reconnectPending;
        private long _workingDirectoryRequestVersion;
        private TerminalSize _requestedTerminalSize = new(120, 40, 0, 0);

        private DateTime _connectedAt;
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _uptimeTimer;

        public SessionView(ISshSession session)
        {
            Session = session;
            _lifetimeToken = _lifetimeCancellation.Token;
            _shellLifetime.ObserveTerminal(session.TerminalState);
            var user = string.IsNullOrWhiteSpace(session.Info.Username) ? "root" : session.Info.Username;
            _prompt = $"{user}@{session.Info.Host}";
            InitializeComponent();

            ReloadSavedCommandSuggestions();

            ApplyTerminalSettings();
            ActualThemeChanged += SessionView_ActualThemeChanged;

            // The name is in the tab and in this tooltip. The line keeps its width for the directory.
            TitleText.Text = $"SSH · {user}@{SshRouteDisplay.FormatEndpoint(Session.Info.Host, Session.Info.Port)}";
            ToolTipService.SetToolTip(TitleText, $"{TitleText.Text} · {Session.Info.Title}");
            UpdateRouteDisplay();
            UpdatePrompt();

            // 업타임 카운터 (연결 중일 때 1초마다 갱신)
            _uptimeTimer = DispatcherQueue.CreateTimer();
            _uptimeTimer.Interval = TimeSpan.FromSeconds(1);
            _uptimeTimer.IsRepeating = true;
            _uptimeTimer.Tick += UptimeTimer_Tick;

            // StateChanged는 백그라운드 스레드에서 올 수 있으므로 UI 스레드로 마샬링
            Session.StateChanged += OnStateChanged;
            Session.SftpStateChanged += OnSftpStateChanged;
            Session.TerminalStateChanged += OnTerminalStateChanged;
            Session.TerminalDataReceived += OnTerminalDataReceived;
            TerminalSurface.InputReceived += (_, data) => _ = SendTerminalBytesAsync(data);
            TerminalSurface.InputNotRepresentable += (_, name) =>
                TerminalEncodingMenu.ShowNotSent(EncodingButton, name);
            TerminalEncodingMenu.Attach(EncodingButton, () => _encodingName, SetTerminalEncoding);
            // A new session starts with the setting. Later changes of the setting leave it alone.
            SetTerminalEncoding(SettingsService.Current.TerminalEncoding);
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
                    TranscriptButton.IsEnabled = false;
                    TerminalStatusText.Text = Loc.T("터미널 렌더러 오류", "Terminal renderer error");
                    ToolTipService.SetToolTip(TerminalStatus, message);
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
            Session.SftpStateChanged -= OnSftpStateChanged;
            Session.TerminalStateChanged -= OnTerminalStateChanged;
            Session.TerminalDataReceived -= OnTerminalDataReceived;
            _uptimeTimer.Stop();
            _uptimeTimer.Tick -= UptimeTimer_Tick;
            ActualThemeChanged -= SessionView_ActualThemeChanged;
            TerminalSurface.Loaded -= TerminalSurface_Loaded;
            TerminalSurface.TerminalSizeChanged -= TerminalSurface_TerminalSizeChanged;
            Interlocked.Increment(ref _workingDirectoryRequestVersion);
            ClearTerminalBacklog();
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

        private void UptimeTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
        {
            if (!IsDetached) UpdateStatusPill(Session.State);
        }

        private void SessionView_ActualThemeChanged(FrameworkElement sender, object args)
        {
            if (IsDetached) return;
            UpdateStatusPill(Session.State);
            UpdateSftpPill(Session.SftpState);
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
            UpdateSftpPill(Session.SftpState);
            UpdateTerminalStatus(Session.TerminalState);
            UpdateConnectionInfo(Session.State);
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

        // ── 세션 상태 / 업타임 필 ──

        private void OnStateChanged(object? sender, SessionState state)
        {
            LaunchStartup?.ObserveSession(state);
            if (!IsDetached) DispatcherQueue.TryEnqueue(() => ApplyState(state));
        }

        private void OnSftpStateChanged(object? sender, SftpConnectionState state)
            => DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsDetached) UpdateSftpPill(state);
            });

        private void OnTerminalStateChanged(object? sender, TerminalState state)
        {
            if (IsDetached) return;
            LaunchStartup?.ObserveTerminal(state);
            _shellLifetime.ObserveTerminal(state);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsDetached) return;
                if (state == TerminalState.Opening)
                {
                    // Retire output queued by the previous PTY generation before the new
                    // stream can publish its startup prompt.
                    ClearTerminalBacklog();
                    TerminalSurface.Reset();
                }
                UpdateTerminalStatus(state);
                if (state == TerminalState.Open)
                    TerminalSurface.FocusOnReady();
            });
        }

        private void OnTerminalDataReceived(object? sender, TerminalDataReceivedEventArgs e)
        {
            if (IsDetached) return;
            var data = e.Data.ToArray();
            lock (_terminalOutputGate)
            {
                if (IsDetached) return;
                // Text of a server that does not write UTF-8 becomes UTF-8 here, as it arrives.
                // So what arrived before the encoding was changed keeps how it was read.
                if (_textEncoding is { } encoding)
                {
                    data = encoding.Decode(data);
                    if (data.Length == 0) return;
                }
                if (data.Length > MaxTerminalBacklogBytes)
                {
                    _terminalDroppedBytes += _terminalQueuedBytes + data.LongLength;
                    _terminalOutputQueue.Clear();
                    _terminalQueuedBytes = 0;
                    _terminalBacklogResetPending = true;
                }
                else
                {
                    if (_terminalQueuedBytes + data.Length > MaxTerminalBacklogBytes)
                    {
                        // A partial VT stream can leave UTF-8/escape parser state invalid.
                        // Drop the whole pending generation and request an explicit screen
                        // reset instead of silently trimming arbitrary leading bytes.
                        _terminalDroppedBytes += _terminalQueuedBytes;
                        _terminalOutputQueue.Clear();
                        _terminalQueuedBytes = 0;
                        _terminalBacklogResetPending = true;
                    }

                    _terminalOutputQueue.Enqueue(data);
                    _terminalQueuedBytes += data.Length;
                }
            }
            QueueTerminalDrain();
        }

        private void QueueTerminalDrain()
        {
            if (IsDetached || Interlocked.Exchange(ref _terminalDrainQueued, 1) != 0)
                return;

            if (!DispatcherQueue.TryEnqueue(DrainTerminalOutput))
            {
                Interlocked.Exchange(ref _terminalDrainQueued, 0);
                ClearTerminalBacklog();
            }
        }

        private void DrainTerminalOutput()
        {
            if (IsDetached)
            {
                Interlocked.Exchange(ref _terminalDrainQueued, 0);
                ClearTerminalBacklog();
                return;
            }
            List<byte[]> batch = [];
            long droppedBytes;
            bool resetScreen;
            lock (_terminalOutputGate)
            {
                var batchBytes = 0;
                while (_terminalOutputQueue.Count > 0 && batchBytes < MaxTerminalDrainBytes)
                {
                    var data = _terminalOutputQueue.Dequeue();
                    _terminalQueuedBytes -= data.Length;
                    batchBytes += data.Length;
                    batch.Add(data);
                }

                droppedBytes = _terminalDroppedBytes;
                resetScreen = _terminalBacklogResetPending;
                _terminalDroppedBytes = 0;
                _terminalBacklogResetPending = false;
            }

            if (resetScreen)
            {
                var warning = Loc.T(
                    $"\r\n[sutty: 터미널 출력이 너무 빨라 {droppedBytes:N0}바이트를 버리고 화면을 재설정했습니다.]\r\n",
                    $"\r\n[sutty: terminal output exceeded the 4 MiB backlog; dropped {droppedBytes:N0} bytes and reset the screen.]\r\n");
                TerminalSurface.Reset(warning);
            }

            foreach (var data in batch)
                TerminalSurface.Write(data);

            Interlocked.Exchange(ref _terminalDrainQueued, 0);
            if (HasTerminalBacklog())
                QueueTerminalDrain();
        }

        private bool HasTerminalBacklog()
        {
            lock (_terminalOutputGate)
                return _terminalOutputQueue.Count > 0 || _terminalBacklogResetPending;
        }

        /// <summary>
        /// Changes the encoding of this session only, without reconnecting. It applies to what
        /// arrives and what is typed from now on; the screen and scrollback stay as they are.
        /// </summary>
        private void SetTerminalEncoding(string? name)
        {
            name = TerminalTextEncoding.Normalize(name);
            var encoding = name == TerminalTextEncoding.Utf8 ? null : new TerminalTextEncoding(name);
            // A new instance: half a character of the old encoding is not read on in the new one.
            lock (_terminalOutputGate)
                _textEncoding = encoding;
            TerminalSurface.InputEncoding = encoding;
            _encodingName = name;
            EncodingButton.Content = name;
        }

        private void ClearTerminalBacklog()
        {
            lock (_terminalOutputGate)
            {
                _textEncoding?.Reset();
                _terminalOutputQueue.Clear();
                _terminalQueuedBytes = 0;
                _terminalDroppedBytes = 0;
                _terminalBacklogResetPending = false;
            }
        }

        private void UpdateTerminalStatus(TerminalState state)
        {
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
                TerminalStatus,
                state == TerminalState.Failed
                    ? Session.LastTerminalError ?? Loc.T("알 수 없는 오류", "Unknown error")
                    : !Session.SupportsTerminalResize && state == TerminalState.Open
                        ? Loc.T(
                            "현재 SSH 엔진에서는 실행 중 PTY 크기 변경을 사용할 수 없습니다.",
                            "Runtime PTY resize is unavailable in the active SSH engine.")
                        : null);
        }

        private static string StatusResourceKey(SessionState state) => state switch
        {
            SessionState.Connected => "StatusGreen",
            SessionState.Connecting or SessionState.Disconnecting => "StatusAmber",
            SessionState.Failed => "StatusRed",
            _ => "StatusIdle",
        };

        private void UpdateStatusPill(SessionState state)
        {
            var label = state switch
            {
                SessionState.Connecting => "CONNECTING",
                SessionState.Connected => $"CONNECTED {DateTime.Now - _connectedAt:hh\\:mm\\:ss}",
                SessionState.Disconnecting => "DISCONNECTING",
                SessionState.Disconnected => "DISCONNECTED",
                SessionState.Failed => "FAILED",
                _ => "READY",
            };
            var resourceKey = StatusResourceKey(state);
            var foreground = ThemeResources.Brush(this, resourceKey);

            StatusPillText.Text = label;
            ToolTipService.SetToolTip(StatusPill, label);
            StatusPillText.Foreground = foreground;
            StatusPill.Background = ThemeResources.Brush(this, resourceKey + "Bg");
        }

        private void UpdateSftpPill(SftpConnectionState state)
        {
            if (Session.State != SessionState.Connected || state == SftpConnectionState.NotConnected)
            {
                SftpPill.Visibility = Visibility.Collapsed;
                return;
            }

            SftpPill.Visibility = Visibility.Visible;
            var (label, resourceKey) = state switch
            {
                SftpConnectionState.Ready => (Loc.T("SFTP 준비됨", "SFTP ready"), "AccentTeal"),
                SftpConnectionState.Unavailable => (Loc.T("SFTP 사용 불가", "SFTP unavailable"), "StatusRed"),
                _ => (Loc.T("SFTP 연결 중", "SFTP connecting"), "StatusAmber"),
            };
            SftpPillText.Text = label;
            ToolTipService.SetToolTip(SftpPill, label);
            SftpPillText.Foreground = ThemeResources.Brush(this, resourceKey);
        }

        private void UpdateConnectionInfo(SessionState state)
        {
            var negotiated = Session.NegotiatedInfo;
            var available = state == SessionState.Connected && negotiated is not null;
            ConnectionInfoButton.IsEnabled = available || IsBastionRoute;
            CopyConnectionInfoButton.IsEnabled = available;
            ConnectionInfoTextBox.Text = negotiated is null
                ? Loc.T(
                    "SSH 연결이 완료되면 협상 정보를 확인할 수 있습니다.",
                    "Negotiated information is available after the SSH connection completes.")
                : FormatConnectionInfo(negotiated);
            CopyConnectionInfoStatus.Visibility = Visibility.Collapsed;
            UpdateConnectionInfoToolTip();
        }

        private void UpdateConnectionInfoToolTip()
        {
            var action = Session.NegotiatedInfo is null
                ? Loc.T("연결 뒤 SSH 협상 정보를 확인할 수 있습니다.",
                    "SSH negotiation details are available after connecting.")
                : Loc.T("협상된 SSH 알고리즘과 호스트 키 지문을 확인합니다.",
                    "Inspect negotiated SSH algorithms and the host-key fingerprint.");
            var route = IsBastionRoute ? RouteDetailsText.Text + Environment.NewLine : "";
            var details = $"{route}{action}\nroute={Session.CorrelationContext.RouteId} · " +
                $"correlation={Session.CorrelationContext.CorrelationId}";
            ToolTipService.SetToolTip(ConnectionInfoButton, details);
            AutomationProperties.SetHelpText(ConnectionInfoButton, details);
        }

        private bool IsBastionRoute => Session.Info.Route?.Type == ConnectionRouteType.SshJump;

        private void UpdateRouteDisplay()
        {
            RoutePillText.Text = IsBastionRoute
                ? Loc.T("Bastion · 베타", "Bastion · Beta")
                : Session.Info.Route?.DisplayName ??
                    Session.CorrelationContext.RouteType.ToString().ToUpperInvariant();
            RouteDetailsPanel.Visibility = IsBastionRoute ? Visibility.Visible : Visibility.Collapsed;
            RouteDetailsText.Text = IsBastionRoute
                ? SshRouteDisplay.FormatPath(Session.Info, Loc.T("내 PC", "This PC"))
                : "";
            AutomationProperties.SetName(ConnectionInfoButton, IsBastionRoute
                ? Loc.T("Bastion 베타 연결 경로와 SSH 연결 정보", "Bastion Beta route and SSH connection information")
                : Loc.T("SSH 연결 정보", "SSH connection information"));
            UpdateConnectionInfoToolTip();
        }

        private void ConnectionInfoFlyout_Opening(object sender, object e)
        {
            var availableWidth = Math.Min(ActualWidth, XamlRoot?.Size.Width ?? ActualWidth);
            ConnectionInfoPanel.Width = Math.Clamp(availableWidth - 48, 120, 420);
        }

        private void SessionLayout_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (SessionHeaderGrid is null) return;
            var compact = e.NewSize.Width < 560;
            SessionHeaderGrid.RowSpacing = compact ? 4 : 0;
            SessionHeaderGrid.ColumnDefinitions[1].Width = compact
                ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            SessionHeaderGrid.ColumnDefinitions[2].Width = compact ? new GridLength(0) : GridLength.Auto;
            SessionHeaderGrid.ColumnDefinitions[3].Width = compact ? new GridLength(0) : GridLength.Auto;
            Grid.SetColumnSpan(SessionIdentity, compact ? 4 : 1);
            Grid.SetRow(SftpPill, compact ? 1 : 0);
            Grid.SetColumn(SftpPill, compact ? 0 : 1);
            SftpPill.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            Grid.SetRow(ConnectionInfoButton, compact ? 1 : 0);
            Grid.SetColumn(ConnectionInfoButton, compact ? 1 : 2);
            ConnectionInfoButton.HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
            Grid.SetRow(ReconnectButton, compact ? 2 : 0);
            Grid.SetColumn(ReconnectButton, compact ? 1 : 3);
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
            var info = Session.Info;

            if (state == SessionState.Connected)
            {
                if (!_uptimeTimer.IsRunning)
                {
                    _connectedAt = DateTime.Now;
                    _uptimeTimer.Start();
                }
            }
            else
            {
                _uptimeTimer.Stop();
            }

            UpdateStatusPill(state);
            UpdateSftpPill(Session.SftpState);
            UpdateConnectionInfo(state);
            UpdateReconnectAction(state);

            var connected = state == SessionState.Connected;
            CommandBox.IsEnabled = connected;
            RunButton.IsEnabled = connected;
            TerminalSurface.IsEnabled = connected;

            if (initial) return;

            switch (state)
            {
                case SessionState.Connecting:
                    AddSystemCell($"Connecting to {info.Host}:{info.Port} as {_prompt} ...");
                    break;

                case SessionState.Connected:
                    AddSystemCell("Connected.");
                    if (TerminalSurface.IsLoaded)
                        _ = EnsureTerminalStartedAsync();
                    break;

                case SessionState.Disconnecting:
                    AddSystemCell("Disconnecting ...");
                    break;

                case SessionState.Disconnected:
                    AddSystemCell($"Connection to {info.Host} closed.");
                    break;

                case SessionState.Failed:
                    AddSystemCell($"Connection failed: {Session.LastError ?? "unknown error"}");
                    break;
            }
        }

        public void SetReconnectPending(bool pending)
        {
            _reconnectPending = pending;
            ReconnectButton.Content = pending
                ? Loc.T("재연결 중…", "Reconnecting…")
                : Loc.T("재연결", "Reconnect");
            UpdateReconnectAction(Session.State);
        }

        private void UpdateReconnectAction(SessionState state)
        {
            var available = ReconnectPolicy.GetDisposition(state, Session.Info) !=
                            ReconnectDisposition.Unavailable;
            ReconnectButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            ReconnectButton.IsEnabled = available && !_reconnectPending;
        }

        private void ReconnectButton_Click(object sender, RoutedEventArgs e) => RequestReconnect();

        /// <summary>Asks for a reconnect, as the button does. Ignored while one is pending or unavailable.</summary>
        internal void RequestReconnect()
        {
            if (_reconnectPending ||
                ReconnectPolicy.GetDisposition(Session.State, Session.Info) ==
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

        /// <summary>
        /// Command/Multi 패널 등 외부에서 이 세션에 명령을 실행할 때 사용.
        /// 실행 결과(출력)를 돌려주므로 Multi 그리드가 셀에 미리보기를 띄울 수 있다.
        /// </summary>
        public async Task<string> RunExternalCommandAsync(string command)
            => (await RunCommandCoreAsync(command)).CombinedOutput;

        /// <summary>Structured result used by Multi so exit failures cannot look successful.</summary>
        public Task<CommandExecutionResult> RunExternalCommandDetailedAsync(
            string command,
            CancellationToken cancellationToken = default)
            => RunCommandCoreAsync(command, cancellationToken);

        // 프롬프트에 항상 현재 경로를 보여준다: /var/www ❯
        private void UpdatePrompt()
            => InputPrompt.Text = $"{_cwd} ❯";

        /// <summary>
        /// Validate and change Sutty's explicit REPL working directory. This does not infer
        /// cwd from arbitrary PTY output and does not silently inject input into the PTY.
        /// </summary>
        public async Task<bool> ChangeWorkingDirectoryAsync(string remotePath)
            => await ResolveWorkingDirectoryAsync(remotePath) is not null;

        /// <summary>
        /// Prepares a safely quoted POSIX cd command without opening a shell, probing a
        /// directory, writing terminal input, changing Commands cwd, or running a command.
        /// The workspace shows/copies this text; the user chooses when to paste and execute.
        /// </summary>
        public string PrepareDirectoryCommand(string remotePath)
            => TerminalDirectoryCommand.Prepare(remotePath);

        private async Task<string?> ResolveWorkingDirectoryAsync(
            string remotePath,
            long? expectedRequestVersion = null)
        {
            if (IsDetached) return null;
            try { await _commandGate.WaitAsync(_lifetimeToken); }
            catch (OperationCanceledException) when (IsDetached) { return null; }
            try
            {
                return await ResolveWorkingDirectoryCoreAsync(
                    remotePath, expectedRequestVersion, cancellationToken: _lifetimeToken);
            }
            catch (OperationCanceledException) when (IsDetached) { return null; }
            finally
            {
                _commandGate.Release();
            }
        }

        private async Task<string?> ResolveWorkingDirectoryCoreAsync(
            string remotePath,
            long? expectedRequestVersion = null,
            Action<CommandExecutionResult>? resultCaptured = null,
            CancellationToken cancellationToken = default)
        {
            if (IsDetached || Session.State != SessionState.Connected || string.IsNullOrWhiteSpace(remotePath))
                return null;

            var requestVersion = expectedRequestVersion ??
                Interlocked.Increment(ref _workingDirectoryRequestVersion);
            if (expectedRequestVersion.HasValue &&
                Volatile.Read(ref _workingDirectoryRequestVersion) != requestVersion)
                return null;

            var target = remotePath.Trim();
            var result = await Session.ExecuteCommandAsync(
                $"cd {ShellDirectoryArgument(_cwd)} 2>/dev/null || exit $?; " +
                $"cd {ShellDirectoryArgument(target)} 2>/dev/null && pwd",
                cancellationToken);
            resultCaptured?.Invoke(result);
            var output = result.StandardOutput.Trim();
            var resolved = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault()?.Trim();

            if (resolved is null || !resolved.StartsWith('/'))
                return null;
            if (IsDetached || Volatile.Read(ref _workingDirectoryRequestVersion) != requestVersion)
                return null;

            _cwd = resolved;
            UpdatePrompt();
            WorkingDirectoryChanged?.Invoke(this, _cwd);
            return resolved;
        }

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
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, _lifetimeToken);
            try { await _commandGate.WaitAsync(cancellation.Token); }
            catch (OperationCanceledException) when (IsDetached) { return ClosedCommandResult(command); }
            try
            {
                return await RunCommandCoreLockedAsync(command, cancellation.Token);
            }
            finally
            {
                _commandGate.Release();
            }
        }

        private async Task<CommandExecutionResult> RunCommandCoreLockedAsync(
            string command,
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
                        cancellationToken);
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
                        cancellationToken);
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
            ClearTerminalBacklog();
            TerminalSurface.Reset();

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
                // Session shutdown owns cancellation; state events update the badge.
            }
            catch (Exception ex)
            {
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
