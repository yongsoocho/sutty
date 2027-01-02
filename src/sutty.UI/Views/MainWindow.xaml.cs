using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Diagnostics;
using sutty.Core.Commands;
using sutty.Core.Models;
using sutty.Core.Security;
using sutty.Core.Routing;
using sutty.Core.Sessions;
using sutty.Core.Sftp;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.Controls;
using sutty.UI.Services;
using sutty.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;

namespace sutty.UI.Views
{
    public sealed partial class MainWindow : Window
    {
        public sutty.UI.ViewModels.MainViewModel ViewModel { get; }

        /// <summary>동시에 열 수 있는 로컬/SSH 작업 탭 최대 개수.</summary>
        private const int MaxSessions = 16;
        private const int BroadcastOutputPreviewLimit = 16_384;

        private readonly SessionManager _sessions = new();
        private readonly AppShellViewModel _shellState = new();
        private readonly NavigationService _navigation;
        private readonly ConnectionWorkflowService _connectionWorkflow = new();
        private readonly Dictionary<AppGlobalPage, FrameworkElement> _globalPages = [];
        private readonly Dictionary<SessionView, SessionWorkspaceView> _sessionWorkspaces = [];
        private readonly List<HostListPanel> _hostPanels = [];
        private readonly SemaphoreSlim _hostKeyPromptGate = new(1, 1);
        private SupportBundleContext? _lastFailedSupportContext;
        private DateTimeOffset _lastFailedSupportOccurredUtc = DateTimeOffset.MinValue;
        private long _lastFailedSupportSequence;
        private HomeDashboardPanel? _homeDashboard;
        private SettingsPanel? _embeddedSettings;
        private MultiCommandPanel? _multiCommandPanel;
        private readonly DetailsPaneWidthState _detailsPaneWidth = new();
        private bool _isBottomDetailsPane;
        private bool _updatingDetailsLayout;
        private string _appIconPath = "";
        private bool _isMultiView;
        private TerminalRendererControl? _pasteTarget;
        // Horizontal gap between neighbouring session tabs, in DIP. Height, padding and font are unchanged.
        private static readonly Thickness SessionTabSpacing = new(0, 0, 2, 0);
        private Windows.System.VirtualKey _repeatingKey;
        private int _broadcastInProgress;
        private CancellationTokenSource? _broadcastCancellation;
        private Task _broadcastCancellationNotification = Task.CompletedTask;
        private readonly MultiSftpTransferCoordinator _multiSftpCoordinator = new();
        private readonly SftpTransferQueueStore _sftpTransferQueue = SftpTransferQueueStore.Default;
        private readonly string _multiSftpTargetLeaseOwnerToken = Guid.NewGuid().ToString("N");
        private MultiSftpBatchResult? _lastMultiSftpBatch;
        private MultiSftpOperation _lastMultiSftpOperation;
        private string? _lastMultiSftpSourcePath;
        private string? _lastMultiSftpDestinationPath;
        private string? _lastMultiSftpQueueJobId;
        private SftpTransferOptions? _lastMultiSftpOptions;
        private int _multiSftpInProgress;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _workspaceSaveTimer;
        private readonly sutty.Command.SuttyLaunchRequest _launchRequest;
        private bool _startupWorkspaceHandled;
        private bool _launchedSavedSsh;
        private bool _restoringWorkspace;
        private bool _windowClosing;
        private bool _suppressWorkspacePersistence;
        private bool _suppressTabActivation;

        private enum MultiSftpOperation
        {
            None,
            Upload,
            Download,
        }

        public MainWindow()
            : this(sutty.Command.SuttyLaunchRequest.Default)
        {
        }

        public MainWindow(sutty.Command.SuttyLaunchRequest? launchRequest, bool hostOnly = false)
        {
            _launchRequest = launchRequest ?? sutty.Command.SuttyLaunchRequest.Default;
            _hostOnly = hostOnly;
            _launchWindow = hostOnly || _launchRequest.Action != sutty.Command.SuttyLaunchAction.Default;
            _navigation = new NavigationService(_shellState);
            _tabDrag = new PaneTabDrag<TabViewItem>(_panes);
            ViewModel = new sutty.UI.ViewModels.MainViewModel();
            InitializeComponent();
            InitializePanes();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleBarDragRegion);

            System.IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WindowId windowId =
                Win32Interop.GetWindowIdFromWindow(hwnd);
            AppWindow appWindow =
                AppWindow.GetFromWindowId(windowId);
            _appIconPath = System.IO.Path.Combine(
                System.AppContext.BaseDirectory, "Assets", "sutty.ico");
            appWindow.SetIcon(_appIconPath);
            appWindow.Closing += AppWindow_Closing;
            InitializeTitleBarInteraction();
            Activated += MainWindow_Activated;

            // sutty를 닫으면 설정 창도 같이 닫고, 저장 안 된 패널 폭이 있으면 마저 저장
            Closed += (_, _) =>
            {
                _windowClosing = true;
                _windowLifetime.Cancel();
                CancelPanelFocus();
                _endTabDrag?.Invoke();
                CompleteLaunchRuns();
                if (_globalPages.TryGetValue(AppGlobalPage.Assistant, out var page) && page is ChatWorkspace chat)
                    chat.Close();
                StopTrackingShellTabs();
                RequestBroadcastCancellation();
                FlushWorkspaceSnapshot();
                FlushRightPanelWidth();
                foreach (var localView in GetOpenLocalTerminalViews())
                {
                    ReleaseLocalFileBrowser(localView);
                    _ = localView.CloseAsync();
                }
                LocalCredentialVault.Default.Dispose();
            };

            ApplyTheme(SettingsService.Current.Theme);

            // 저장된 창 크기 복원 + 리사이즈 시 디바운스 저장
            Helpers.WindowSizePersistence.Attach(this,
                s => new SizeInt32(s.MainWindowWidth, s.MainWindowHeight),
                (s, size) => { s.MainWindowWidth = size.Width; s.MainWindowHeight = size.Height; });

            RestoreRightPanelWidth();
            Root.SizeChanged += (_, _) => UpdateDetailsPaneWidth();
            HideDetailsPane();
            InitializeWorkspacePersistence();
            Root.Loaded += Root_Loaded;

            LeftNav.SelectedItem = LeftNav.MenuItems[0];
        }

        private void InitializeWorkspacePersistence()
        {
            _workspaceSaveTimer = DispatcherQueue.CreateTimer();
            _workspaceSaveTimer.Interval = TimeSpan.FromMilliseconds(500);
            _workspaceSaveTimer.IsRepeating = false;
            _workspaceSaveTimer.Tick += (_, _) => SaveWorkspaceSnapshotNow();
        }

        private async void Root_Loaded(object sender, RoutedEventArgs e)
        {
            if (_startupWorkspaceHandled)
                return;

            _startupWorkspaceHandled = true;
            Root.Loaded -= Root_Loaded;
            StartupLogo.IsActive = !_launchWindow;
            try { await InitializeWorkspaceAsync(); }
            finally { StartupLogo.IsActive = false; }
        }

        private async Task InitializeWorkspaceAsync()
        {
            SilenceAltMenuLookup();
            _windowReady.TrySetResult();
            try
            {
                if (_hostOnly)
                {
                    // This window only receives requests from other launches. It keeps
                    // no workspace of its own and leaves when nothing is asked of it.
                    _suppressWorkspacePersistence = true;
                    StartIdleHostTimer();
                }
                else if (_launchRequest.Action == sutty.Command.SuttyLaunchAction.Default)
                {
                    await RestoreWorkspaceAsync();
                }
                else
                {
                    // An explicit process launch must not replace the normal window's
                    // persisted workspace when multiple Sutty instances are open.
                    _suppressWorkspacePersistence = true;
                    // This process's own request: its result is the process exit code.
                    await RunLaunchAsync(new LaunchRun(local: true), _launchRequest);
                }
            }
            catch (Exception error)
            {
                _restoringWorkspace = false;
                Debug.WriteLine($"Workspace restore failed: {error.GetType().Name}");
            }
            finally
            {
                if (!_hostOnly && !_windowClosing && !_closedLastTab && OpenTabs.Count == 0)
                {
                    if (_launchRequest.Action == sutty.Command.SuttyLaunchAction.Default ||
                        (_launchRequest.Action == sutty.Command.SuttyLaunchAction.OpenSavedHost && !_launchedSavedSsh))
                    {
                        await OpenLocalTerminalTabAsync();
                        // The first tab applied the saved panel state. Show the default
                        // page only when that state is "open, default page".
                        if (SettingsService.Current.RightPanelOpen &&
                            SettingsService.Current.RightPanelKind.Length == 0)
                            SelectNavigationItem("Home");
                    }
                    else
                    {
                        // A rejected or cancelled external request must never start a local shell.
                        Close();
                    }
                }
                // The restore dialog can disappear before the startup navigation finishes.
                if (!_windowClosing && !_closedLastTab)
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
                        HostsNavigationItem, "Sutty.StartupReady.Hosts");
            }
        }

        private void QueueWorkspaceSnapshot()
        {
            if (_restoringWorkspace || _windowClosing || _suppressWorkspacePersistence ||
                !SettingsService.Current.RestoreWorkspaceOnStartup ||
                _workspaceSaveTimer is null)
            {
                return;
            }

            _workspaceSaveTimer.Stop();
            _workspaceSaveTimer.Start();
        }

        private void FlushWorkspaceSnapshot()
        {
            _workspaceSaveTimer?.Stop();
            if (_suppressWorkspacePersistence)
                return;
            if (SettingsService.Current.RestoreWorkspaceOnStartup)
                SaveWorkspaceSnapshotNow();
            else
                WorkspaceStateStore.Clear();
        }

        private void SaveWorkspaceSnapshotNow()
        {
            if (_restoringWorkspace || _suppressWorkspacePersistence ||
                !SettingsService.Current.RestoreWorkspaceOnStartup)
                return;

            var tabs = new List<WorkspaceTabState>(MaxSessions);
            var selectedIndex = -1;
            foreach (var tab in OpenTabs)
            {
                WorkspaceTabState? state = tab.DataContext switch
                {
                    LocalTerminalView localView when localView.CanRestoreWorkspace => new WorkspaceTabState
                    {
                        Kind = WorkspaceTabKinds.LocalTerminal,
                        LocalShell = localView.ShellKind == LocalShellKind.CommandPrompt
                            ? WorkspaceLocalShells.CommandPrompt : WorkspaceLocalShells.PowerShell,
                    },
                    SessionView sessionView when
                        !string.IsNullOrWhiteSpace(sessionView.Session.Info.SavedHostId) =>
                        new WorkspaceTabState
                        {
                            Kind = WorkspaceTabKinds.SavedHost,
                            SavedHostId = sessionView.Session.Info.SavedHostId!,
                        },
                    _ => null,
                };
                if (state is null)
                    continue;

                if (ReferenceEquals(SelectedTab, tab))
                    selectedIndex = tabs.Count;
                tabs.Add(state);
            }

            if (selectedIndex < 0 && tabs.Count > 0)
                selectedIndex = 0;
            var result = WorkspaceStateStore.Save(new WorkspaceSnapshot
            {
                Tabs = tabs,
                SelectedIndex = selectedIndex,
                SavedAtUtc = DateTimeOffset.UtcNow,
            });
            if (!result.Succeeded)
                Debug.WriteLine($"Workspace save failed: {result.Error?.GetType().Name}");
        }

        // Set while the tabs of the last run are opened again.
        private WorkspaceRestore<TabViewItem>? _restore;

        /// <summary>
        /// Adds a new tab in front. While the last run is restored, a tab made for that can stay
        /// behind the one the user is working in, and any other new tab is the user's choice.
        /// </summary>
        private void AddTab(TabViewItem tab, TerminalRendererControl terminal, WorkspaceRestore<TabViewItem>? restore)
        {
            if (restore is null)
            {
                _restore?.UserChose();
                _panes.Add(tab);
                return;
            }
            restore.Add(tab);
            terminal.UserInputReceived += RestoredTerminal_UserInputReceived;
        }

        // Typing is a choice as well. It means nothing once the restore has ended.
        private void RestoredTerminal_UserInputReceived(object? sender, EventArgs e) => _restore?.UserChose();

        private async Task RestoreWorkspaceAsync()
        {
            var settings = SettingsService.Current;
            if (!settings.RestoreWorkspaceOnStartup)
                return;

            var snapshot = WorkspaceStateStore.Load();
            if (snapshot.Tabs.Count == 0)
                return;

            // Restore can wait for user confirmation or network access.
            StartupLogo.IsActive = false;
            var localCount = snapshot.Tabs.Count(tab =>
                tab.Kind == WorkspaceTabKinds.LocalTerminal);
            var sshCount = snapshot.Tabs.Count - localCount;
            if (WorkspaceStateStore.RequiresConfirmation(snapshot, settings.ConfirmWorkspaceRestore))
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = Helpers.Loc.T("이전 작업공간 복원", "Restore previous workspace"),
                    Content = sshCount == 0 ? Helpers.Loc.T(
                        $"로컬 탭 {localCount}개를 복원할까요?\n\n새 셸을 열며 이전 명령은 재실행하지 않습니다.",
                        $"Restore {localCount} local tab(s)?\n\nThey open new shells. Commands will not replay.") : Helpers.Loc.T(
                        $"로컬 탭 {localCount}개와 SSH 탭 {sshCount}개를 복원할까요?\n\nSSH 탭은 저장 호스트로 새 셸을 엽니다. 이전 명령을 재실행하거나 터널을 시작하지 않습니다.",
                        $"Restore {localCount} local tab(s) and {sshCount} SSH tab(s)?\n\nSSH tabs open new shells via Saved Hosts. Commands will not replay and tunnels will stay stopped."),
                    PrimaryButtonText = Helpers.Loc.T("복원", "Restore"),
                    SecondaryButtonText = Helpers.Loc.T("새로 시작", "Start fresh"),
                    DefaultButton = ContentDialogButton.Primary,
                };
                // "Start fresh" forgets the list. Only its button may do that, not a stray Enter or Esc.
                dialog.Closing += (_, args) => args.Cancel = args.Result == ContentDialogResult.None && !_windowClosing;
                // Nor may closing the window now, which would save the tabs that are open: none.
                _restoringWorkspace = true;
                var answer = ContentDialogResult.None;
                try { answer = await dialog.ShowThemedAsync(); }
                finally { _restoringWorkspace = false; }
                if (answer == ContentDialogResult.Secondary) WorkspaceStateStore.Clear();
                if (answer != ContentDialogResult.Primary) return;
            }

            _restoringWorkspace = true;
            try
            {
                var restore = _restore = new WorkspaceRestore<TabViewItem>(_panes);
                var snapshotTabs = snapshot.Tabs.Take(MaxSessions).ToList();
                for (var snapshotIndex = 0; snapshotIndex < snapshotTabs.Count; snapshotIndex++)
                {
                    var tab = snapshotTabs[snapshotIndex];
                    restore.Opening(snapshotIndex);
                    if (tab.Kind == WorkspaceTabKinds.LocalTerminal)
                    {
                        await OpenLocalTerminalTabAsync(shellKind:
                            tab.LocalShell == WorkspaceLocalShells.CommandPrompt
                                ? LocalShellKind.CommandPrompt : LocalShellKind.PowerShell, restore: restore);
                    }
                    else if (tab.Kind == WorkspaceTabKinds.SavedHost &&
                             !string.IsNullOrWhiteSpace(tab.SavedHostId))
                    {
                        try
                        {
                            if (sutty.Command.HostProfileStore.GetById(tab.SavedHostId) is { IsExternalCommand: false, IsTelnet: false } profile)
                                await OpenHistoryDraftAsync(CreateHostInfo(profile), restore: restore);
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                                      Microsoft.Data.Sqlite.SqliteException or ArgumentException)
                        {
                            Debug.WriteLine($"Workspace Saved Host restore failed: {error.GetType().Name}");
                        }
                    }
                }

                if (restore.Selected(snapshot.SelectedIndex) is { } selected)
                {
                    SelectTab(selected);
                    SwitchSelectedSession();
                    UpdateSessionArea();
                }
            }
            finally
            {
                _restore = null;
                _restoringWorkspace = false;
                SaveWorkspaceSnapshotNow();
            }
        }

        private static ViewModels.HostInfoModel CreateHostInfo(sutty.Command.HostProfile profile) => new()
        {
            LaunchKind = profile.LaunchKind,
            LaunchCommand = profile.LaunchCommand,
            ProfileId = profile.Id,
            IsSavedProfile = true,
            CredentialId = profile.CredentialId,
            Alias = profile.DisplayName,
            Hostname = profile.Host,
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

        private async Task OpenLaunchDraftAsync(SshConnectionInfo draft, string commandFile)
        {
            LaunchExitCode = LaunchExit.Cancelled;
            if (draft.Username.Length == 0)
            {
                var login = new TextBox { Header = Helpers.Loc.T("사용자 이름", "Username") };
                var dialog = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot, Title = $"{draft.Host}:{draft.Port}",
                    Content = login, PrimaryButtonText = "OK",
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    IsPrimaryButtonEnabled = false,
                };
                login.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(login.Text);
                if (await ShowConnectionDialogAsync(dialog) != ContentDialogResult.Primary) return;
                draft.Username = login.Text.Trim();
            }
            try
            {
                if (commandFile.Length != 0)
                    await RunLaunchFileAsync(draft, commandFile);
                else if (draft.TryAgentBeforePassword || await ConfirmRouteCredentialsAsync(draft))
                    await OpenSessionTabAsync(draft, launchOwned: true);
            }
            finally { draft.ClearTransientSecrets(); }
        }

        private async Task HandleLaunchRequestAsync(sutty.Command.SuttyLaunchRequest request)
        {
            if (request.Action == sutty.Command.SuttyLaunchAction.ShowVersion)
            {
                await ShowLaunchDialogAsync(
                    Helpers.Loc.T("Sutty 버전", "Sutty version"),
                    Helpers.AppReleaseInfo.DisplayVersion +
                    (string.IsNullOrWhiteSpace(Helpers.AppReleaseInfo.BuildMetadata)
                        ? ""
                        : $"\nBuild {Helpers.AppReleaseInfo.BuildMetadata}"));
                return;
            }

            if (request.Action == sutty.Command.SuttyLaunchAction.ShowHelp)
            {
                await ShowLaunchDialogAsync(
                    Helpers.Loc.T("Sutty 명령줄", "Sutty command line"),
                    Helpers.Loc.T(
                        "저장 Host 열기:\n\nsutty.exe --host <저장 Host ID 또는 정확한 이름>\n\n버전 확인:\n\nsutty.exe --version\n\nsutty.exe -ssh [user@]host [port | -P port] [-l user] [-i keyfile | -agent] [-hostkey SHA256:…] [-t | -m file]\nsutty.exe -load \"Saved Host\"\n\nsutty.exe -telnet [user@]host [port | -P port] [-l user]\nsutty.exe telnet://host[:port]/\n\nTelnet은 -telnet 또는 telnet:// 주소로 지정한 경우에만 해석합니다. 포트 번호로 프로토콜을 정하지 않습니다. 처음 연결할 때 평문 통신 안내에 동의해야 하며 인자로 생략할 수 없습니다. 로그인 정보는 자동 입력하지 않습니다.\n\n-C는 호환을 위해 허용하며 압축을 켜지 않습니다.\n\n비밀번호와 개인키 암호는 명령줄 인자로 받지 않습니다.",
                        "Open a Saved Host:\n\nsutty.exe --host <Saved Host ID or exact name>\n\nShow version:\n\nsutty.exe --version\n\nsutty.exe -ssh [user@]host [port | -P port] [-l user] [-i keyfile | -agent] [-hostkey SHA256:…] [-t | -m file]\nsutty.exe -load \"Saved Host\"\n\nsutty.exe -telnet [user@]host [port | -P port] [-l user]\nsutty.exe telnet://host[:port]/\n\nTelnet is read only from -telnet or a telnet:// address. A port number never selects the protocol. The first connection asks you to accept a plaintext warning, which no argument can skip. No login is typed for you.\n\n-C is accepted for compatibility and does not enable compression.\n\nPasswords and private-key passphrases are not accepted as command-line arguments."));
                return;
            }

            if (request.Action == sutty.Command.SuttyLaunchAction.Invalid)
            {
                LaunchExitCode = LaunchExit.Invalid;
                var reason = request.ErrorCode switch
                {
                    "PROFILE" => Helpers.Loc.T("프로필 이름을 한 번만 지정하세요. 길이는 1~128자입니다.", "Specify one profile name of 1–128 characters."),
                    "FORWARD" => Helpers.Loc.T("-L, -R, -D 형식과 포트 중복을 확인하세요. 최대 16개입니다.", "Check -L, -R or -D syntax, duplicate ports and the 16-rule limit."),
                    "HOSTKEY" => Helpers.Loc.T("-hostkey에 SHA256: 형식의 지문을 지정하세요.", "Use a SHA256: fingerprint with -hostkey."),
                    "COMMAND_PATH" => Helpers.Loc.T("-m 명령 파일의 로컬 경로를 확인하세요.", "Check the local command file path for -m."),
                    "KEY_PATH" => Helpers.Loc.T("-i 개인 키 파일의 로컬 경로를 확인하세요.", "Check the local private key path for -i."),
                    "COMMAND_MODE" => Helpers.Loc.T("-T에는 -m이 필요합니다. -m은 -t 또는 포트 전달과 함께 사용할 수 없습니다.", "-T requires -m. Do not combine -m with -t or forwarding."),
                    "AUTH_CONFLICT" => Helpers.Loc.T("-agent와 -noagent 또는 -i를 함께 사용할 수 없습니다.", "Do not combine -agent with -noagent or -i."),
                    "PROFILE_CONFLICT" => Helpers.Loc.T("프로필 사용 시 사용자 이름을 확인하고 별도 호스트, -m, 포트 전달을 제거하세요.", "Check the profile username and remove any separate host, -m or forwarding."),
                    "INVALID_QUOTES" => Helpers.Loc.T("따옴표가 닫혔는지 확인하세요.", "Check for unmatched quotes."),
                    "INVALID_HOST_REFERENCE" => Helpers.Loc.T("--host 뒤에 저장된 이름이나 ID를 1~128자로 입력하세요.", "Supply a saved name or ID of 1–128 characters after --host."),
                    "INVALID_ROLE" => Helpers.Loc.T("실행 파일 경로와 .role 파일의 읽기 권한 및 내용(ssh, sftp 또는 telnet)을 확인하세요.", "Check the executable path and .role file permissions and contents (ssh, sftp or telnet)."),
                    "TELNET_PROFILE" => Helpers.Loc.T("Telnet과 저장 세션(-load 또는 @이름)은 함께 지정할 수 없습니다. 둘 중 하나만 남기세요. Telnet은 호스트와 포트를 직접 지정합니다.", "Telnet and a saved session (-load or @name) cannot be combined. Keep only one. Telnet takes the host and port directly."),
                    "TELNET_URI" => Helpers.Loc.T("Telnet 주소는 telnet://host[:port]/ 형식만 사용하세요. 사용자 이름, 비밀번호, 경로, ? 및 # 뒤의 값은 제거하세요. IPv6 주소는 대괄호로 감싸세요.", "Use only telnet://host[:port]/. Remove any username, password, path, query or fragment. Put an IPv6 address in brackets."),
                    "TERMINAL_ONLY" => Helpers.Loc.T("SSH 전용 실행은 호스트에 직접 연결해야 합니다. -load, -m, 포트 전달은 사용할 수 없습니다.", "SSH-only launch requires a direct host without -load, -m or forwarding."),
                    "SFTP_FORMAT" => Helpers.Loc.T("SFTP 주소 한 개만 전달하세요. 예: sftp://user@host:22/path", "Pass one SFTP URL, e.g. sftp://user@host:22/path"),
                    "SFTP_LOGIN" => Helpers.Loc.T("SFTP 주소의 @ 앞에는 사용자 이름만 입력하세요. 비밀번호는 제외하세요.", "Use only a username before @ in the SFTP URL. Omit the password."),
                    "SFTP_PATH" => Helpers.Loc.T("SFTP 경로의 % 인코딩과 . 또는 .. 경로 요소를 확인하세요.", "Check SFTP path encoding and remove . or .. segments."),
                    "PASSWORD_OPTION" => Helpers.Loc.T("외부 앱에서 비밀번호 옵션(-pw 등)과 값을 제거하세요. 비밀번호는 Sutty에서 입력하세요.", "Remove the password option (such as -pw) and its value from the launcher. Enter the password in Sutty."),
                    "UNKNOWN_OPTION" => Helpers.Loc.T("지원하지 않는 옵션입니다. 외부 앱의 실행 옵션을 확인하세요. SSH 포트는 대문자 -P를 사용하세요.", "Unsupported option. Check the launcher settings. Use uppercase -P for the SSH port."),
                    "DUPLICATE_OPTION" => Helpers.Loc.T("같은 옵션을 한 번만 지정하세요.", "Specify each option only once."),
                    "OPTION_VALUE" => Helpers.Loc.T("옵션 뒤에 유효한 값이 필요합니다. 공백이 있는 경로는 따옴표로 감싸세요.", "Supply a valid option value. Quote paths containing spaces."),
                    "INVALID_PORT" => Helpers.Loc.T("포트는 1~65535 사이의 정수로 입력하세요.", "Enter a port from 1 to 65535."),
                    "EXTRA_ARGUMENT" => Helpers.Loc.T("호스트 뒤에 불필요한 값이 있습니다. 공백과 따옴표를 확인하세요.", "Unexpected extra argument. Check spacing and quotes."),
                    "MISSING_HOST" => Helpers.Loc.T("호스트가 필요합니다. 예: -ssh user@host -P 22 또는 -telnet host 23", "Provide a host, e.g. -ssh user@host -P 22 or -telnet host 23"),
                    "DUPLICATE_USER" => Helpers.Loc.T("user@host와 -l 중 하나로만 사용자를 지정하세요.", "Use either user@host or -l to specify the user."),
                    "INVALID_LOGIN" => Helpers.Loc.T("사용자 이름에서 공백과 @, :, / 문자를 제거하세요.", "Remove whitespace and @, : or / from the username."),
                    "INVALID_HOST" => Helpers.Loc.T("호스트 이름이나 IP 주소를 확인하세요. SFTP 주소는 sftp://user@host:port/ 형식으로 맨 앞에 하나만 입력하세요.", "Check the hostname or IP. Pass an SFTP address alone, first on the line, as sftp://user@host:port/."),
                    _ => Helpers.Loc.T("프로필, 인증, 명령 파일 및 포트 전달 옵션의 값과 조합을 확인하세요.", "Check profile, authentication, command file and forwarding options for invalid values or conflicts."),
                };
                var position = request.ArgumentNumber > 0
                    ? Helpers.Loc.T($" · {request.ArgumentNumber}번째 인자", $" · argument {request.ArgumentNumber}")
                    : "";
                await ShowLaunchDialogAsync(
                    Helpers.Loc.T("명령줄 확인", "Check command line"),
                    $"{request.ErrorCode}{position}\n\n{reason}\n\nsutty.exe --help");
                return;
            }

            if (request.Telnet is { } telnet)
            {
                await OpenTelnetLaunchAsync(telnet);
                return;
            }

            if (request.Target is { } target)
            {
                var draft = new SshConnectionInfo
                {
                    Host = target.Host, Port = target.Port, Username = target.Username,
                    Mode = request.Mode, InitialRemotePath = request.InitialRemotePath,
                    AuthMethod = target.AuthMethod, PrivateKeyPath = target.KeyPath,
                    PortForwardings = [.. target.Forwardings], RequiredHostKey = target.RequiredHostKey,
                    KeepAliveSeconds = SettingsService.Current.DefaultKeepAliveSeconds,
                    SaveProfile = false,
                };
                await OpenLaunchDraftAsync(draft, target.CommandFile);
                return;
            }

            var sshOnly = request.Action == sutty.Command.SuttyLaunchAction.LoadSshProfile;
            if (!sshOnly && request.Action != sutty.Command.SuttyLaunchAction.OpenSavedHost)
                return;

            try
            {
                if (sshOnly) LaunchExitCode = LaunchExit.Connection;
                var profile = ResolveLaunchProfile(request.SavedHostReference, sshOnly, out var ambiguous);
                if (sshOnly)
                {
                    var transient = sutty.Command.PuttySessionLookup.Find(request.SavedHostReference, request.Overrides);
                    if (transient != null)
                    {
                        if (profile != null || ambiguous) throw new InvalidDataException();
                        var loaded = _connectionWorkflow.LoadSavedHostDraft(
                            CreateHostInfo(transient), request.Overrides?.RequiredHostKey, transient.TryAgentBeforePassword);
                        if (!loaded.RouteProfile.CanConnect || loaded.SavedDataReadFailed)
                            throw new InvalidDataException();
                        await OpenLaunchDraftAsync(loaded.Draft, "");
                        return;
                    }
                    // Never send a saved vault credential to an overridden endpoint.
                    if (request.Overrides != null) throw new InvalidDataException();
                }
                if (profile is null)
                {
                    if (sshOnly) LaunchExitCode = LaunchExit.Invalid;
                    await ShowLaunchDialogAsync(
                        Helpers.Loc.T("저장 Host를 찾을 수 없음", "Saved Host not found"),
                        ambiguous
                            ? Helpers.Loc.T(
                                "같은 이름의 저장 Host가 여러 개입니다. 고유한 Host ID를 사용하세요.",
                                "More than one Saved Host has that name. Use its unique Host ID.")
                            : Helpers.Loc.T(
                                $"'{request.SavedHostReference}' 저장 Host가 없습니다.",
                                $"Saved Host '{request.SavedHostReference}' does not exist."));
                    return;
                }

                if (sshOnly && (profile.IsExternalCommand || profile.IsTelnet))
                {
                    LaunchExitCode = LaunchExit.Invalid;
                    await ShowLaunchDialogAsync("Sutty", Helpers.Loc.T(
                        "SSH 저장 Host만 사용할 수 있습니다.", "Only saved SSH profiles can be loaded."));
                    return;
                }
                if (profile.IsTelnet)
                {
                    await OpenTelnetLaunchAsync(new sutty.Command.TelnetLaunchTarget(profile.Host, profile.Port, ""));
                    return;
                }
                _launchedSavedSsh = !profile.IsExternalCommand;
                if (_launchedSavedSsh) LaunchExitCode = LaunchExit.Connection;
                await OpenHistoryDraftAsync(CreateHostInfo(profile), launchOwned: _launchedSavedSsh);
            }
            catch (InvalidDataException)
            {
                LaunchExitCode = LaunchExit.Invalid;
                await ShowLaunchDialogAsync("Sutty", Helpers.Loc.T(
                    "저장 세션 이름이 중복되거나 지원하지 않는 설정 또는 옵션이 있습니다.",
                    "Ambiguous saved session or unsupported settings or overrides."));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                          Microsoft.Data.Sqlite.SqliteException or ArgumentException)
            {
                Debug.WriteLine($"Command-line Saved Host open failed: {error.GetType().Name}");
                await ShowLaunchDialogAsync(
                    Helpers.Loc.T("저장 Host 열기 실패", "Could not open Saved Host"),
                    Helpers.Loc.T(
                        "저장 Host 데이터베이스를 읽을 수 없습니다.",
                        "The Saved Host database could not be read."));
            }
        }

        private static sutty.Command.HostProfile? ResolveLaunchProfile(
            string reference,
            bool nameOnly,
            out bool ambiguous)
        {
            ambiguous = false;
            if (!nameOnly && reference.Length <= 128 && reference.All(character =>
                    char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
            {
                if (sutty.Command.HostProfileStore.GetById(reference) is { } byId)
                    return byId;
            }

            var exactMatches = sutty.Command.HostProfileStore.GetAll(limit: int.MaxValue)
                .Where(profile => string.Equals(
                    profile.DisplayName,
                    reference,
                    StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToList();
            ambiguous = exactMatches.Count > 1;
            return exactMatches.Count == 1 ? exactMatches[0] : null;
        }

        private async Task ShowLaunchDialogAsync(string title, string message)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = title,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                },
                CloseButtonText = Helpers.Loc.T("확인", "OK"),
                DefaultButton = ContentDialogButton.Close,
            };
            await ShowConnectionDialogAsync(dialog);
        }

        // ── 오른쪽 패널 폭: 스플리터 드래그 → 디바운스 저장 ──

        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _panelWidthSaveTimer;

        private void RestoreRightPanelWidth()
        {
            var saved = SettingsService.Current.RightPanelWidth;
            _detailsPaneWidth.Restore(saved);

            _panelWidthSaveTimer = DispatcherQueue.CreateTimer();
            _panelWidthSaveTimer.Interval = TimeSpan.FromMilliseconds(600);
            _panelWidthSaveTimer.IsRepeating = false;
            _panelWidthSaveTimer.Tick += (_, _) =>
            {
                SettingsService.Current.RightPanelWidth = (int)_detailsPaneWidth.PreferredWidth;
                SettingsService.Save();
            };

            _panelStateSaveTimer = DispatcherQueue.CreateTimer();
            _panelStateSaveTimer.Interval = TimeSpan.FromMilliseconds(600);
            _panelStateSaveTimer.IsRepeating = false;
            _panelStateSaveTimer.Tick += (_, _) => SaveRightPanelState();

            RightPanelHost.SizeChanged += (_, _) =>
            {
                if (_updatingDetailsLayout || _isBottomDetailsPane ||
                    RightPanelHost.Visibility != Visibility.Visible)
                    return;
                // The splitter changes the column's requested width. Arrangement-only
                // size changes must not replace the saved preference after a window resize.
                if (!RightPanelColumn.Width.IsAbsolute ||
                    !_detailsPaneWidth.CaptureResize(RightPanelColumn.Width.Value))
                    return;
                _panelWidthSaveTimer.Stop();
                _panelWidthSaveTimer.Start(); // 드래그 중 이벤트 폭주 → 마지막만 저장
            };
        }

        // ── 오른쪽 패널 열림 여부와 종류: 다음 실행 때 패널만 복원 ──

        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _panelStateSaveTimer;
        private bool _rightPanelStateApplied;

        /// <summary>
        /// Applies the saved panel state once, when the first tab exists. Until then the
        /// constructor's default page must not be recorded over the saved value. Only the
        /// panel is restored: no command runs and no connection opens here.
        /// </summary>
        private void ApplyStartupRightPanelState()
        {
            if (_rightPanelStateApplied || _windowClosing) return;
            _rightPanelStateApplied = true;
            var settings = SettingsService.Current;
            if (!settings.RightPanelOpen)
            {
                ActivateSelectedSession();
                UpdateSessionArea();
            }
            else if (settings.RightPanelKind == "Files") SelectNavigationItem("Transfers");
            else if (settings.RightPanelKind == "Commands") SelectNavigationItem("Commands");
        }

        private void QueueRightPanelState()
        {
            // Show and hide run in pairs during navigation. Only the settled state is saved.
            if (!_rightPanelStateApplied || _windowClosing || _panelStateSaveTimer is null) return;
            _panelStateSaveTimer.Stop();
            _panelStateSaveTimer.Start();
        }

        private void SaveRightPanelState()
        {
            if (!_rightPanelStateApplied) return;
            var open = RightPanelHost.Visibility == Visibility.Visible;
            var kind = !open ? SettingsService.Current.RightPanelKind : RightPanel.Content switch
            {
                TransfersDashboardPanel => "Files",
                CommandsDashboardPanel => "Commands",
                _ => "",
            };
            // An SSH tab can show the same tools in its own side pane, for example
            // after a saved command ran. That is an open panel too.
            if (!open && !_isMultiView && _shellState.Mode == AppShellMode.Session &&
                WorkspaceOf(SelectedTab) is { } selectedWorkspace)
            {
                var sessionKind = selectedWorkspace.CurrentSection switch
                {
                    SessionWorkspaceSection.Files => "Files",
                    SessionWorkspaceSection.Commands => "Commands",
                    _ => null,
                };
                if (sessionKind is not null)
                {
                    open = true;
                    kind = sessionKind;
                }
            }
            if (SettingsService.Current.RightPanelOpen == open && SettingsService.Current.RightPanelKind == kind)
                return;
            SettingsService.Current.RightPanelOpen = open;
            SettingsService.Current.RightPanelKind = kind;
            SettingsService.Save();
        }

        // 창을 닫는 순간 디바운스 대기 중이던 폭을 놓치지 않게 즉시 저장
        private void FlushRightPanelWidth()
        {
            // Closing right after a change must not lose it to the debounce. The close
            // request flushes before any tab is torn down, so this is the state on screen.
            if (_panelStateSaveTimer is { IsRunning: true })
            {
                _panelStateSaveTimer.Stop();
                SaveRightPanelState();
            }
            if (_panelWidthSaveTimer is { IsRunning: true })
            {
                _panelWidthSaveTimer.Stop();
                SettingsService.Current.RightPanelWidth = (int)_detailsPaneWidth.PreferredWidth;
                SettingsService.Save();
            }
        }

        private void ShowDetailsPane()
        {
            RightPanelHost.Visibility = Visibility.Visible;
            UpdateDetailsPaneWidth();
            _navigation.SetDetailsPaneOpen(true);
            QueueRightPanelState();
        }

        private void UpdatePanelTitle()
        {
            // Most pages start with their search box or path. A screen reader still gets the page's name.
            var name = RightPanel.Content switch
            {
                HomeDashboardPanel => Helpers.Loc.T("홈", "Home"),
                Border { Child: HostListPanel } => Helpers.Loc.T("호스트", "Hosts"),
                TransfersDashboardPanel => Helpers.Loc.T("파일과 전송", "Files and transfers"),
                CommandsDashboardPanel => Helpers.Loc.T("명령 모음집", "Command library"),
                ChatWorkspace => Helpers.Loc.T("AI 채팅", "AI Chat"),
                MultiCommandPanel => Helpers.Loc.T("다중 명령", "Multi Command"),
                _ => "",
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(RightPanel, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetLocalizedLandmarkType(RightPanel, name);

            var transfers = RightPanel.Content as TransfersDashboardPanel;
            PanelTitle.Text = transfers is { CloseButtonSpace: 0 } ? transfers.LocalIdentity : "";
            PanelTitle.Visibility = PanelTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateDetailsPaneWidth()
        {
            if (RightPanelHost.Visibility != Visibility.Visible || _updatingDetailsLayout)
                return;
            _updatingDetailsLayout = true;
            try
            {
                // Multi Command owns the center grid and always keeps its command
                // library on the right. Other supporting tools may stack below.
                _isBottomDetailsPane = !_isMultiView && Root.ActualWidth > 0 && Root.ActualWidth < 1100;
                Grid.SetRow(RightPanelHost, _isBottomDetailsPane ? 1 : 0);
                Grid.SetColumn(RightPanelHost, _isBottomDetailsPane ? 1 : 2);
                Grid.SetColumnSpan(RightPanelHost, _isBottomDetailsPane ? 2 : 1);
                RightPanelTopSpacer.Height = new GridLength(_isBottomDetailsPane ? 0 : 38);
                RightPanelBorder.BorderThickness = _isBottomDetailsPane
                    ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
                BottomToolsRow.Height = _isBottomDetailsPane
                    ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                ShellRow.Height = new GridLength(_isBottomDetailsPane ? 1.2 : 1, GridUnitType.Star);
                RightPanelSplitter.Visibility = _isBottomDetailsPane ? Visibility.Collapsed : Visibility.Visible;
                RightPanelColumn.MinWidth = 0;
                if (_isBottomDetailsPane)
                {
                    RightPanelColumn.Width = new GridLength(0);
                }
                else
                {
                    var available = Math.Max(1, Root.ActualWidth - 48);
                    var minimum = Math.Min(400, available * 0.55);
                    var maximum = Math.Min(800, Math.Max(minimum, available - 520));
                    RightPanelColumn.MaxWidth = maximum;
                    RightPanelColumn.MinWidth = minimum;
                    RightPanelColumn.Width = new GridLength(_detailsPaneWidth.ApplyLayout(
                        minimum, maximum, _isMultiView ? 0 : Root.ActualWidth));
                }
            }
            finally { _updatingDetailsLayout = false; }

            // A page keeps its first line clear for the close button. Transfers scrolls as a whole
            // in a low panel, so there the button keeps a row of its own.
            var transfers = RightPanel.Content as TransfersDashboardPanel;
            var sharesRow = transfers is null || !_isBottomDetailsPane && Root.ActualHeight >= 560;
            Grid.SetRow(RightPanel, sharesRow ? 0 : 1);
            Grid.SetRowSpan(RightPanel, sharesRow ? 2 : 1);
            if (transfers is not null) transfers.CloseButtonSpace = sharesRow ? 44 : 0;
            UpdatePanelTitle();
            PlaceCloseButton();
        }

        /// <summary>Centers the close button on the first line of the page.</summary>
        private void PlaceCloseButton() => ClosePanelButton.Margin = new Thickness(8, RightPanel.Content switch
        {
            TransfersDashboardPanel { CloseButtonSpace: 0 } => 2,
            TransfersDashboardPanel { ShowsSsh: true } => 1,
            _ => 8,
        }, 8, RightPanel.Content is TransfersDashboardPanel ? 2 : 4);

        // A search box or chat question that is still loading must not take the keyboard later.
        private void CancelPanelFocus()
        {
            if (RightPanel.Content is Border { Child: HostListPanel hosts })
                hosts.CancelSearchFocus();
            else if (RightPanel.Content is ChatWorkspace chat)
                chat.CancelQuestionFocus();
        }

        private void HideDetailsPane()
        {
            CancelPanelFocus();
            FlushRightPanelWidth();
            RightPanelHost.Visibility = Visibility.Collapsed;
            RightPanelSplitter.Visibility = Visibility.Collapsed;
            RightPanelColumn.MinWidth = 0;
            RightPanelColumn.Width = new GridLength(0);
            BottomToolsRow.Height = new GridLength(0);
            ShellRow.Height = new GridLength(1, GridUnitType.Star);
            RightPanel.Content = null;
            _navigation.SetDetailsPaneOpen(false);
            QueueRightPanelState();
        }

        private void CloseDetailsPane_Click(object sender, RoutedEventArgs e) => CloseGlobalPage();

        /// <summary>
        /// Leaves the open global page for the selected tab and gives its terminal the
        /// keyboard. Tabs and their connections are not touched.
        /// </summary>
        private void CloseGlobalPage()
        {
            ActivateSelectedSession();
            UpdateSessionArea();
            QueueActivePaneFocus(force: true);
        }

        // ── 테마 (전환 UI는 Setting > Appearance에 있음) ──

        private void ApplyTheme(string theme)
        {
            Helpers.ThemeManager.Apply(theme, Root);
            if (_globalPages.TryGetValue(AppGlobalPage.Assistant, out var assistant) && assistant is ChatWorkspace workspace)
                workspace.SelectedChat?.RefreshMascot();
            var preset = Helpers.ThemeManager.Find(theme);
            // Refresh the visible title-bar logo even when RequestedTheme stays the same.
            RailLogo.Fill = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0.08, 1),
                EndPoint = new Windows.Foundation.Point(0.92, 0),
                GradientStops =
                {
                    new GradientStop { Offset = 0, Color = ParseColor(preset.Colors["GradientStart"]) },
                    new GradientStop { Offset = 1, Color = ParseColor(preset.Colors["GradientEnd"]) },
                },
            };
            ApplyTitleBarColors(this, preset);
        }

        private static void ApplyTitleBarColors(Window window, Helpers.ThemePreset preset)
        {
            var titleBar = window.AppWindow.TitleBar;
            var appBackground = ParseColor(preset.Colors["AppBg"]);
            var foreground = ParseColor(preset.Colors["TextPrimary"]);
            var inactiveForeground = ParseColor(preset.Colors["TextFaint"]);
            var hoverBackground = ParseColor(preset.Colors["CardBgHover"]);
            var pressedBackground = ParseColor(preset.Colors["PillBg"]);

            titleBar.BackgroundColor = appBackground;
            titleBar.ForegroundColor = foreground;
            titleBar.InactiveBackgroundColor = appBackground;
            titleBar.InactiveForegroundColor = inactiveForeground;
            titleBar.ButtonBackgroundColor = appBackground;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonHoverBackgroundColor = hoverBackground;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedBackgroundColor = pressedBackground;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonInactiveBackgroundColor = appBackground;
            titleBar.ButtonInactiveForegroundColor = inactiveForeground;
        }

        private static Windows.UI.Color ParseColor(string hex)
        {
            hex = hex.TrimStart('#');
            return Windows.UI.Color.FromArgb(
                255,
                Convert.ToByte(hex[..2], 16),
                Convert.ToByte(hex[2..4], 16),
                Convert.ToByte(hex[4..6], 16));
        }

        // ── 왼쪽 네비게이션 ──

        private void OpenAssistant() => SelectNavigationItem("Assistant");

        private TerminalRendererControl? ActiveTerminal() =>
            _windowClosing || !_shellState.IsSessionContentVisible ? null : TerminalOf(SelectedTab);

        private TerminalRendererControl? CaptureTarget()
        {
            var open = SelectedTab?.DataContext switch
            {
                SessionView ssh => ssh.HasOpenInteractiveTerminal,
                LocalTerminalView local => local.Terminal.TerminalState == TerminalState.Open,
                _ => false,
            };
            return open && ActiveTerminal() is { CanCapture: true } target ? target : null;
        }

        private void RefreshCapture()
        {
            if (RightPanel.Content is ChatWorkspace chat)
                chat.SetCaptureAvailable(CaptureTarget() is not null);
        }

        private async Task<byte[]> CaptureTerminalAsync(CancellationToken token)
        {
            var terminal = CaptureTarget() ?? throw new InvalidOperationException();
            var png = await terminal.CapturePngAsync(token);
            if (!ReferenceEquals(terminal, CaptureTarget())) throw new InvalidOperationException();
            return png;
        }

        private void LeftNav_ItemInvoked(
            NavigationView sender,
            NavigationViewItemInvokedEventArgs args)
        {
            // SelectionChanged handles a new item; an already-selected item does not raise
            // it, so route that invocation explicitly as well.
            if (args.InvokedItemContainer is NavigationViewItem { Tag: string tag })
                SelectNavigationItem(tag);
        }

        private void LeftNav_SelectionChanged(
            NavigationView sender,
            NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItem is not NavigationViewItem { Tag: string tag })
                return;

            var page = tag switch
            {
                "Home" => AppGlobalPage.Home,
                "Hosts" => AppGlobalPage.Hosts,
                "Transfers" => AppGlobalPage.Transfers,
                "Commands" => AppGlobalPage.Commands,
                "Assistant" => AppGlobalPage.Assistant,
                "MultiCommand" => AppGlobalPage.MultiCommand,
                "Settings" => AppGlobalPage.Settings,
                _ => (AppGlobalPage?)null,
            };
            if (page is { } destination)
                NavigateGlobal(destination);
        }

        private void NavigateGlobal(AppGlobalPage page)
        {
            var enteringMultiCommand = page == AppGlobalPage.MultiCommand &&
                !_shellState.IsMultiCommandVisible;
            if (page != AppGlobalPage.Home)
                ClearCachedHomeSecrets();
            _navigation.NavigateGlobal(page);
            _isMultiView = page == AppGlobalPage.MultiCommand;
            if (enteringMultiCommand)
                MultiGrid.ResetSelection();
            MultiGrid.Visibility = Visibility.Collapsed;
            CollapseSessionTools();
            HideDetailsPane();
            FullPageHost.Content = null;
            if (page == AppGlobalPage.Settings)
            {
                FullPageHost.Content = GetGlobalPage(page);
            }
            else
            {
                RightPanel.Content = GetGlobalPage(page);
                if (RightPanel.Content is TransfersDashboardPanel transfers)
                    RefreshTransferTargets(transfers);
                ShowDetailsPane();
            }
            UpdateSessionArea();
        }

        private FrameworkElement GetGlobalPage(AppGlobalPage page)
        {
            if (_globalPages.TryGetValue(page, out var cached))
            {
                if (cached is TransfersDashboardPanel transfers)
                    transfers.RefreshFromStore();
                if (page == AppGlobalPage.Home)
                    _homeDashboard?.RefreshRecentCommands();
                if (page == AppGlobalPage.Hosts)
                {
                    foreach (var hosts in _hostPanels)
                        hosts.RefreshFromStore();
                }
                return cached;
            }

            var created = page switch
            {
                AppGlobalPage.Home => CreateHomeDashboard(),
                AppGlobalPage.Hosts => WrapGlobalPage(CreateHostListPanel()),
                AppGlobalPage.Transfers => CreateTransfersDashboard(),
                AppGlobalPage.Commands => CreateCommandsDashboard(),
                AppGlobalPage.Assistant => new ChatWorkspace(CaptureTerminalAsync),
                AppGlobalPage.MultiCommand => _multiCommandPanel ??= CreateMultiPanel(),
                AppGlobalPage.Settings => CreateEmbeddedSettingsPanel(),
                _ => throw new ArgumentOutOfRangeException(nameof(page)),
            };
            _globalPages[page] = created;
            return created;
        }

        private HomeDashboardPanel CreateHomeDashboard()
        {
            var dashboard = new HomeDashboardPanel
            {
                OwnerWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this),
            };
            dashboard.ConnectRequested += async (_, info) => await OpenSessionTabAsync(info);
            dashboard.SaveEdit = SaveEditedHostAsync;
            dashboard.ReturnToHosts += (_, _) => SelectNavigationItem("Hosts");
            dashboard.LocalCommandLaunchRequested += async (_, request) =>
                await OpenLocalCommandLaunchTabAsync(request);
            _homeDashboard = dashboard;
            return dashboard;
        }

        private void RefreshTransferTargets(TransfersDashboardPanel panel)
        {
            var workspace = ActiveSessionView is { } active &&
                _sessionWorkspaces.TryGetValue(active, out var activeWorkspace) ? activeWorkspace : null;
            var local = SelectedTab?.DataContext as LocalTerminalView;
            panel.SetActiveShell(workspace, local);
            if (ReferenceEquals(RightPanel.Content, panel))
            {
                UpdatePanelTitle();
                PlaceCloseButton();
            }
        }

        private TransfersDashboardPanel CreateTransfersDashboard()
        {
            var panel = new TransfersDashboardPanel();
            panel.ConnectSshRequested += (_, _) => OpenNewSshConnection();
            return panel;
        }

        private void ReleaseLocalFileBrowser(LocalTerminalView local)
        {
            if (_globalPages.TryGetValue(AppGlobalPage.Transfers, out var page) &&
                page is TransfersDashboardPanel transfers)
                transfers.ReleaseLocalShell(local);
        }

        private CommandsDashboardPanel CreateCommandsDashboard()
        {
            var dashboard = new CommandsDashboardPanel();
            dashboard.RunRequested += async (_, command) => await RunCommandOnActiveSessionAsync(command);
            return dashboard;
        }

        private SettingsPanel CreateEmbeddedSettingsPanel()
        {
            if (_embeddedSettings is not null)
                return _embeddedSettings;

            var panel = new SettingsPanel
            {
                OwnerWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this),
                SupportBundleTargetsProvider = CreateSupportBundleTargets,
            };
            panel.SettingsChanged += (_, args) => ApplySettingsChanges(args.Changes);
            panel.ThemeChanged += (_, themeName) => ApplyTheme(themeName);
            _embeddedSettings = panel;
            return panel;
        }

        private static FrameworkElement WrapGlobalPage(FrameworkElement content) => new Border
        {
            Padding = new Thickness(12, 8, 12, 16),
            Child = content,
        };

        private void CollapseSessionTools()
        {
            foreach (var paneId in _panes.PaneIds)
                WorkspaceOf(_panes.SelectedIn(paneId))?.NavigateTo(SessionWorkspaceSection.Terminal);
        }

        private HostListPanel CreateHostListPanel()
        {
            var panel = new HostListPanel { OwnerWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this) };
            panel.NewSshRequested += (_, _) => OpenNewSshConnection(clearDraft: true);
            panel.RouteRequested += async (_, host) => await ChoosePersonalRouteAsync(host);
            panel.ConnectRequested += async (_, host) =>
                await (host.IsRouteKnown ? OpenHistoryDraftAsync(host) : panel.ShowUnknownRouteAsync(host));
            panel.EditRequested += async (_, host) => await EditSavedHostAsync(host);
            _hostPanels.Add(panel);
            return panel;
        }

        private async Task<bool> SaveEditedHostAsync(SshConnectionInfo info)
        {
            if (string.IsNullOrWhiteSpace(info.SavedHostId) || !info.SaveProfile || info.IsOneTimeBastion)
                return false;
            try
            {
                if (!info.IsTelnet) SshConnectionPreflightValidator.Validate(info);
                if (sutty.Command.HostProfileStore.GetById(info.SavedHostId) is not { IsExternalCommand: false })
                    throw new InvalidOperationException();
                if (await PersistSavedProfileAsync(info, editing: true) is null) return false;
                foreach (var hosts in _hostPanels) hosts.RefreshFromStore();
                return true;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                await ShowConnectionDialogAsync(new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = Helpers.Loc.T("호스트 저장 실패", "Could not save host"),
                    Content = Helpers.Loc.T("호스트가 목록에 있는지, 주소와 인증 정보 및 경로가 올바른지 확인하세요.",
                        "Check that the host still exists and verify the address, credentials and route."),
                    CloseButtonText = Helpers.Loc.T("닫기", "Close"),
                });
                return false;
            }
        }

        private async Task EditSavedHostAsync(ViewModels.HostInfoModel host)
        {
            var loaded = _connectionWorkflow.LoadSavedHostDraft(host);
            if (!loaded.RouteProfile.CanConnect)
            {
                await ShowSavedRouteIssueAsync(loaded.RouteProfile, loaded.Draft);
                return;
            }
            SelectNavigationItem("Home");
            _homeDashboard?.ApplyConnectionDraft(loaded.Draft, editSaved: true);
            DispatcherQueue.TryEnqueue(FocusQuickConnect);
        }

        private async Task OpenHistoryDraftAsync(
            ViewModels.HostInfoModel host,
            SessionView? reconnect = null,
            sutty.Command.PersonalRouteChoice? once = null,
            bool launchOwned = false,
            WorkspaceRestore<TabViewItem>? restore = null)
        {
            // Only an explicit host click / --host request reaches this launch route.
            // Workspace restore excludes external profiles before calling this method.
            sutty.Command.HostProfile? saved;
            try
            {
                saved = !string.IsNullOrWhiteSpace(host.ProfileId)
                    ? sutty.Command.HostProfileStore.GetById(host.ProfileId) : null;
            }
            catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or
                                          UnauthorizedAccessException or ArgumentException or FormatException)
            {
                await ShowConnectionDialogAsync(new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = Helpers.Loc.T("저장 호스트 확인 필요", "Saved host needs attention"),
                    Content = Helpers.Loc.T("저장된 연결 종류를 읽지 못했습니다. 저장소를 확인한 뒤 다시 시도하세요.",
                        "The saved connection type could not be read. Check storage and try again."),
                    CloseButtonText = Helpers.Loc.T("확인", "OK"),
                });
                return;
            }
            if (host.IsExternalCommand || saved?.IsExternalCommand == true)
            {
                if (restore is not null) return;
                if (launchOwned || reconnect != null)
                {
                    await ShowPersonalRouteErrorAsync(new InvalidOperationException(
                        Helpers.Loc.T("SSH 프로필이 변경되었습니다.", "The SSH profile changed.")));
                    return;
                }
                try
                {
                    var profile = saved ?? throw new InvalidOperationException("The saved command no longer exists.");
                    var plan = sutty.Command.HostProfileStore.CreateCommandLaunchPlan(profile);
                    if (await OpenLocalCommandLaunchTabAsync(new LocalCommandLaunchRequest(plan, favoriteId: null, displayName: profile.DisplayName)))
                    {
                        try { sutty.Command.HostProfileStore.MarkConnected(profile.Id); }
                        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
                        { Debug.WriteLine($"External favorite timestamp update failed: {error.GetType().Name}"); }
                    }
                }
                catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException or InvalidOperationException or
                                              Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
                {
                    await ShowConnectionDialogAsync(new ContentDialog
                    {
                        XamlRoot = Content.XamlRoot,
                        Title = Helpers.Loc.T("외부 연결 명령 확인", "Review external connection command"),
                        Content = Helpers.Loc.T("저장한 명령을 실행할 수 없습니다. 프로그램 설치와 PATH, 명령 내용을 확인하세요.\n", "The saved command could not launch. Check the installed program, PATH, and command.\n") + error.Message,
                        CloseButtonText = Helpers.Loc.T("확인", "OK"),
                    });
                }
                return;
            }
            if (!string.IsNullOrWhiteSpace(host.ProfileId) && saved is null)
            {
                await ShowPersonalRouteErrorAsync(new InvalidOperationException(Helpers.Loc.T("저장된 호스트가 삭제되었습니다.", "The saved host was deleted.")));
                return;
            }
            var loaded = _connectionWorkflow.LoadSavedHostDraft(host);
            var draft = loaded.Draft;
            if (draft.IsTelnet)
            {
                draft.SaveProfile = false;
                await OpenTelnetTabAsync(draft);
                return;
            }
            if (restore is not null) draft.StartForwardingsOnConnect = false;

            if (!loaded.RouteProfile.CanConnect)
            {
                await ShowSavedRouteIssueAsync(loaded.RouteProfile, draft);
                return;
            }

            if (saved is not null)
            {
                try
                {
                    // Resolve the route at launch, also for CLI, workspace restore and reconnect.
                    var choice = once ?? sutty.Command.PersonalHostRouteStore.Read(saved.Id);
                    if (choice.Mode != sutty.Command.PersonalRouteMode.Profile)
                    {
                        var current = sutty.Command.HostProfileStore.GetById(saved.Id);
                        if (current is null || current.UpdatedAtUtc != saved.UpdatedAtUtc)
                            throw new InvalidOperationException(Helpers.Loc.T("호스트가 변경되었습니다. 다시 여세요.", "The host changed. Open it again."));
                        sutty.Command.PersonalHostRouteStore.Apply(current, choice, draft, _personalGateways);
                    }
                    if (reconnect != null)
                    {
                        if (loaded.SavedDataReadFailed || !ReconnectPolicy.MatchesSavedTarget(reconnect.Session.Info, draft))
                            throw new InvalidOperationException(Helpers.Loc.T(
                                "저장된 대상, 인증 또는 경로를 확인하세요.", "Review the saved target, credentials and route."));
                        draft.SaveProfile = false;
                        draft.StartForwardingsOnConnect = false;
                        draft.TerminalEncoding = reconnect.EncodingName;
                    }
                    if (draft.SaveProfile == false)
                    {
                        if (launchOwned) LaunchExitCode = LaunchExit.Cancelled;
                        if (await ConfirmRouteCredentialsAsync(draft) &&
                            (reconnect == null || CanReconnect(reconnect))) await OpenSessionTabAsync(draft, launchOwned, restore, reconnect);
                        return;
                    }
                }
                catch (Exception error) when (IsRouteError(error))
                {
                    draft.ClearTransientSecrets();
                    await ShowPersonalRouteErrorAsync(error);
                    return;
                }
                finally
                {
                    if (draft.SaveProfile == false) draft.ClearTransientSecrets();
                }
            }

            // Imported and shared hosts can lack what only this PC or this user knows.
            static bool NoKey(SshAuthMethod method, string path) =>
                method == SshAuthMethod.PublicKey && !File.Exists(path);
            var viaJump = draft.Route.Type == ConnectionRouteType.SshJump;
            var incomplete = string.IsNullOrWhiteSpace(draft.Username) || NoKey(draft.AuthMethod, draft.PrivateKeyPath) ||
                (viaJump && (string.IsNullOrWhiteSpace(draft.Route.Username) ||
                             NoKey(draft.Route.AuthMethod, draft.Route.PrivateKeyPath)));
            if (loaded.SavedDataReadFailed || incomplete)
            {
                var warning = new ContentDialog
                {
                    Title = Helpers.Loc.T("저장 Host 확인 필요", "Saved Host needs attention"),
                    Content = incomplete ? Helpers.Loc.T(
                        "이 호스트에는 사용자 이름이나 이 PC의 개인 키 파일 같은 연결 정보가 빠져 있습니다. 연결 편집기에서 채운 뒤 연결하면 저장됩니다.",
                        "This host lacks something it needs, such as a username or a private-key file on this PC. Fill it in in the connection editor; connecting saves it.")
                        : Helpers.Loc.T(
                        "재연결에 필요할 수 있는 자격증명이 저장되어 있지 않거나 읽히지 않았습니다. 연결 편집기에서 비밀번호, 키 Passphrase, Proxy 또는 SSH Jump 자격증명을 확인한 뒤 연결하세요.",
                        "A credential that may be required for reconnect is not stored or could not be read. Review the password, key passphrase, and proxy or SSH Jump credentials in the connection editor before connecting."),
                    PrimaryButtonText = Helpers.Loc.T("연결 정보 확인", "Review connection"),
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };
                if (await ShowConnectionDialogAsync(warning) != ContentDialogResult.Primary)
                    return;

                SelectNavigationItem("Home");
                // Completing a host saves it, as the notice says. A password that could not be read is only used.
                draft.SaveProfile = incomplete;
                _homeDashboard?.ApplyConnectionDraft(loaded.Draft);
                DispatcherQueue.TryEnqueue(FocusQuickConnect);
                return;
            }

            // History cards execute a connection instead of returning to the editor.
            // Secrets never live in SQLite, so request only a missing password in place.
            draft.SaveProfile = false;
            if (launchOwned) LaunchExitCode = LaunchExit.Cancelled;
            if (viaJump && draft.Route.AuthMethod == SshAuthMethod.Password && string.IsNullOrEmpty(draft.Route.Password))
            {
                if (!await ConfirmRouteCredentialsAsync(draft)) return;
            }
            else if (draft.AuthMethod == SshAuthMethod.Password &&
                string.IsNullOrEmpty(draft.Password) &&
                !await PromptForHistoryPasswordAsync(draft))
            {
                return;
            }

            await OpenSessionTabAsync(draft, launchOwned, restore);
        }

        private bool CanReconnect(SessionView view) =>
            !_windowClosing && _sessionWorkspaces.ContainsKey(view) &&
            ReconnectPolicy.GetDisposition(view.ShownState, view.Session.Info) != ReconnectDisposition.Unavailable;

        private async Task ShowSavedRouteIssueAsync(
            sutty.Command.HostRouteProfile route,
            SshConnectionInfo draft)
        {
            var source = string.IsNullOrWhiteSpace(route.SourceType)
                ? ""
                : $" ({route.SourceType})";
            var message = route.State == sutty.Command.SavedRouteState.Unsupported
                ? Helpers.Loc.T(
                    $"이 저장 Host는 더 이상 지원하지 않는 연결 경로{source}를 사용합니다. " +
                    "Host를 편집하여 Direct, Proxy 또는 SSH Jump 경로를 다시 선택하세요.",
                    $"This Saved Host uses a connection route{source} that is no longer supported. " +
                    "Edit the host and select Direct, Proxy, or SSH Jump again.")
                : Helpers.Loc.T(
                    "이 저장 Host의 연결 경로 정보가 손상되었습니다. " +
                    "Host를 편집하여 Direct, Proxy 또는 SSH Jump 경로를 다시 선택하세요.",
                    "This Saved Host has corrupt connection-route data. " +
                    "Edit the host and select Direct, Proxy, or SSH Jump again.");
            var dialog = new ContentDialog
            {
                Title = Helpers.Loc.T("저장된 연결 경로 확인", "Saved route needs attention"),
                Content = $"{message}\n\n{Helpers.Loc.T("오류 코드", "Error code")}: {route.ErrorCode}",
                PrimaryButtonText = Helpers.Loc.T("Host 편집", "Edit host"),
                CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
            };
            if (await ShowConnectionDialogAsync(dialog) != ContentDialogResult.Primary)
                return;

            // Preserve the fail-closed choice in the editor. The user must either choose
            // a supported indirect route or deliberately turn Strict route off for Direct.
            draft.Route = new ConnectionRoute();
            draft.RoutePolicy = new ConnectionRoutePolicy { DisableDirect = true };
            draft.SaveProfile = !string.IsNullOrWhiteSpace(draft.SavedHostId);
            SelectNavigationItem("Home");
            _homeDashboard?.ApplyConnectionDraft(draft, editSaved: draft.SaveProfile);
        }

        private async Task<bool> PromptForHistoryPasswordAsync(SshConnectionInfo draft)
        {
            var passwordBox = new PasswordBox
            {
                Header = Helpers.Loc.T("비밀번호", "Password"),
                PlaceholderText = Helpers.Loc.T("SSH 비밀번호 입력", "Enter SSH password"),
                MinWidth = 320,
            };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new TextBlock
            {
                Text = $"{draft.Username}@{draft.Host}:{draft.Port}",
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(passwordBox);

            var dialog = new ContentDialog
            {
                Title = Helpers.Loc.T("접속 기록에서 연결", "Connect from history"),
                Content = content,
                PrimaryButtonText = Helpers.Loc.T("연결", "Connect"),
                CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                IsPrimaryButtonEnabled = false,
                XamlRoot = Content.XamlRoot,
            };
            passwordBox.PasswordChanged += (_, _) =>
                dialog.IsPrimaryButtonEnabled = passwordBox.Password.Length > 0;
            dialog.Opened += (_, _) => passwordBox.Focus(FocusState.Programmatic);

            if (await ShowConnectionDialogAsync(dialog) != ContentDialogResult.Primary)
                return false;

            draft.Password = passwordBox.Password;
            return draft.Password.Length > 0;
        }

        private MultiCommandPanel CreateMultiPanel()
        {
            var panel = new MultiCommandPanel
            {
                OwnerWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this),
            };
            panel.BroadcastRequested += async (_, command) =>
                await BroadcastFromPanelAsync(panel, command);
            panel.BroadcastStopWaitingRequested += (_, _) => RequestBroadcastCancellation();
            panel.SftpUploadRequested += async (_, request) =>
                await UploadToSelectedSessionsAsync(panel, request);
            panel.SftpDownloadRequested += async (_, request) =>
                await DownloadFromSelectedSessionsAsync(panel, request);
            panel.SftpRetryFailedRequested += async (_, _) =>
                await RetryFailedSftpTargetsAsync(panel);
            panel.SftpResumePendingRequested += async (_, _) =>
                await ResumePendingSftpTransferAsync(panel);
            RefreshRecoveredSftpCount(panel);
            return panel;
        }

        private async Task UploadToSelectedSessionsAsync(
            MultiCommandPanel panel,
            MultiSftpUploadRequest request)
        {
            if (Interlocked.CompareExchange(ref _multiSftpInProgress, 1, 0) != 0)
            {
                panel.ShowSftpStatus(
                    "이미 다중 SFTP 전송이 실행 중입니다.",
                    "A multi-server SFTP transfer is already running.");
                return;
            }

            panel.ResetSftpTargets();
            panel.SetSftpRunning(true, Helpers.Loc.T(
                "선택한 서버별로 업로드를 준비합니다…",
                "Preparing the upload for each selected server…"));
            try
            {
                var (targets, selectedCount) = GetSelectedSftpTargets(request.RemoteDirectory);
                if (targets.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "SFTP를 사용할 수 있는 체크된 SSH 세션이 없습니다.",
                        "No checked SSH session has an available SFTP subsystem.");
                    return;
                }

                var skipped = selectedCount - targets.Length;
                if (skipped > 0)
                {
                    panel.ShowSftpStatus(
                        $"SFTP 사용 불가 또는 로컬 대상 {skipped}개를 제외하고 전송합니다.",
                        $"Uploading after excluding {skipped} local or SFTP-unavailable target(s).");
                }

                var options = await ConfirmMultiSftpTransferAsync(
                    targets,
                    sutty.Core.Sftp.SftpTransferDirection.Upload,
                    request.LocalPath,
                    request.RemoteDirectory);
                if (options is null)
                {
                    panel.ShowSftpStatus(
                        "다중 SFTP 업로드를 취소했습니다.",
                        "Multi-server SFTP upload was cancelled.");
                    return;
                }
                var queueJob = CreateQueuedJob(
                    SftpQueueMode.FanOut,
                    sutty.Core.Sftp.SftpTransferDirection.Upload,
                    request.LocalPath,
                    request.RemoteDirectory,
                    targets,
                    options);
                _sftpTransferQueue.Upsert(queueJob);
                _lastMultiSftpOperation = MultiSftpOperation.Upload;
                _lastMultiSftpSourcePath = request.LocalPath;
                _lastMultiSftpDestinationPath = request.RemoteDirectory;
                _lastMultiSftpQueueJobId = queueJob.Id;
                _lastMultiSftpOptions = options = options with { JobId = queueJob.Id };
                var progress = CreateMultiSftpProgress(panel, queueJob.Id);
                using var leasedTargets = AcquireMultiSftpTargetLeases(
                    queueJob.Id,
                    targets,
                    retryOnly: false);
                if (leasedTargets.Targets.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "선택한 서버의 전송 실행권을 얻지 못했습니다. 전송 센터에서 상태를 확인하세요.",
                        "Could not claim the selected targets. Check their status in Transfer Center.");
                    return;
                }
                _lastMultiSftpBatch = await _multiSftpCoordinator.UploadAsync(
                    request.LocalPath,
                    leasedTargets.Targets,
                    options,
                    progress);
                PersistMultiSftpBatch(queueJob.Id, _lastMultiSftpBatch);
                panel.CompleteSftpBatch(_lastMultiSftpBatch);
            }
            catch (Exception error)
            {
                Debug.WriteLine($"Multi-server SFTP upload failed: {error}");
                panel.ShowSftpStatus(
                    $"다중 SFTP 업로드를 시작하지 못했습니다: {error.Message}",
                    $"Could not start the multi-server SFTP upload: {error.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _multiSftpInProgress, 0);
                panel.SetSftpRunning(false);
                RefreshRecoveredSftpCount(panel);
            }
        }

        private async Task DownloadFromSelectedSessionsAsync(
            MultiCommandPanel panel,
            MultiSftpDownloadRequest request)
        {
            if (Interlocked.CompareExchange(ref _multiSftpInProgress, 1, 0) != 0)
            {
                panel.ShowSftpStatus(
                    "이미 다중 SFTP 전송이 실행 중입니다.",
                    "A multi-server SFTP transfer is already running.");
                return;
            }

            panel.ResetSftpTargets();
            panel.SetSftpRunning(true, Helpers.Loc.T(
                "선택한 서버들의 다운로드를 준비합니다…",
                "Preparing downloads from the selected servers…"));
            try
            {
                var (sources, selectedCount) = GetSelectedSftpTargets(request.RemotePath);
                if (sources.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "SFTP를 사용할 수 있는 체크된 SSH 세션이 없습니다.",
                        "No checked SSH session has an available SFTP subsystem.");
                    return;
                }

                var skipped = selectedCount - sources.Length;
                if (skipped > 0)
                {
                    panel.ShowSftpStatus(
                        $"SFTP 사용 불가·로컬·중복 대상 {skipped}개를 제외합니다.",
                        $"Excluding {skipped} local, duplicate, or SFTP-unavailable target(s).");
                }

                var options = await ConfirmMultiSftpTransferAsync(
                    sources,
                    sutty.Core.Sftp.SftpTransferDirection.Download,
                    request.RemotePath,
                    request.LocalDirectory);
                if (options is null)
                {
                    panel.ShowSftpStatus(
                        "다중 SFTP 다운로드를 취소했습니다.",
                        "Multi-server SFTP download was cancelled.");
                    return;
                }
                var queueJob = CreateQueuedJob(
                    SftpQueueMode.FanIn,
                    sutty.Core.Sftp.SftpTransferDirection.Download,
                    request.RemotePath,
                    request.LocalDirectory,
                    sources,
                    options);
                _sftpTransferQueue.Upsert(queueJob);
                _lastMultiSftpOperation = MultiSftpOperation.Download;
                _lastMultiSftpSourcePath = request.RemotePath;
                _lastMultiSftpDestinationPath = request.LocalDirectory;
                _lastMultiSftpQueueJobId = queueJob.Id;
                _lastMultiSftpOptions = options = options with { JobId = queueJob.Id };
                var progress = CreateMultiSftpProgress(panel, queueJob.Id);
                using var leasedTargets = AcquireMultiSftpTargetLeases(
                    queueJob.Id,
                    sources,
                    retryOnly: false);
                if (leasedTargets.Targets.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "선택한 서버의 전송 실행권을 얻지 못했습니다. 전송 센터에서 상태를 확인하세요.",
                        "Could not claim the selected targets. Check their status in Transfer Center.");
                    return;
                }
                _lastMultiSftpBatch = await _multiSftpCoordinator.DownloadAsync(
                    request.RemotePath,
                    request.LocalDirectory,
                    leasedTargets.Targets,
                    options,
                    progress);
                PersistMultiSftpBatch(queueJob.Id, _lastMultiSftpBatch);
                panel.CompleteSftpBatch(_lastMultiSftpBatch);
            }
            catch (Exception error)
            {
                Debug.WriteLine($"Multi-server SFTP download failed: {error}");
                panel.ShowSftpStatus(
                    $"다중 SFTP 다운로드를 시작하지 못했습니다: {error.Message}",
                    $"Could not start the multi-server SFTP download: {error.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _multiSftpInProgress, 0);
                panel.SetSftpRunning(false);
                RefreshRecoveredSftpCount(panel);
            }
        }

        private async Task RetryFailedSftpTargetsAsync(MultiCommandPanel panel)
        {
            if (_lastMultiSftpBatch is null ||
                _lastMultiSftpOperation == MultiSftpOperation.None ||
                string.IsNullOrWhiteSpace(_lastMultiSftpSourcePath) ||
                string.IsNullOrWhiteSpace(_lastMultiSftpDestinationPath))
            {
                panel.ShowSftpStatus(
                    "재시도할 이전 실패 기록이 없습니다.",
                    "There is no previous failed transfer to retry.");
                return;
            }
            if (Interlocked.CompareExchange(ref _multiSftpInProgress, 1, 0) != 0)
            {
                panel.ShowSftpStatus(
                    "이미 다중 SFTP 전송이 실행 중입니다.",
                    "A multi-server SFTP transfer is already running.");
                return;
            }

            panel.SetSftpRunning(true, Helpers.Loc.T(
                "실패한 서버만 다시 전송합니다…",
                "Retrying failed servers only…"));
            try
            {
                if (string.IsNullOrWhiteSpace(_lastMultiSftpQueueJobId))
                {
                    panel.ShowSftpStatus(
                        "재시도할 전송 큐 기록이 없습니다.",
                        "The transfer queue record for this retry is unavailable.");
                    return;
                }

                var failedTargets = _lastMultiSftpBatch.Failed
                    .Select(status => status.Target)
                    .ToArray();
                using var leasedTargets = AcquireMultiSftpTargetLeases(
                    _lastMultiSftpQueueJobId,
                    failedTargets,
                    retryOnly: true);
                if (leasedTargets.Targets.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "실패 대상이 이미 실행 중이거나 더 이상 재시도할 수 없습니다.",
                        "The failed targets are already running or are no longer retryable.");
                    return;
                }

                var leasedFailures = new MultiSftpBatchResult(leasedTargets.Targets
                    .Select(target => new MultiSftpTargetStatus(target, MultiSftpTargetState.Failed))
                    .ToArray());
                var progress = CreateMultiSftpProgress(panel, _lastMultiSftpQueueJobId);
                _lastMultiSftpBatch = _lastMultiSftpOperation == MultiSftpOperation.Upload
                    ? await _multiSftpCoordinator.RetryFailedAsync(
                        _lastMultiSftpSourcePath,
                        leasedFailures,
                        (_lastMultiSftpOptions ?? CreateSftpTransferOptions(SftpConflictPolicy.Skip)) with
                        {
                            AskRestart = SftpConflictDialog.CreateRestartQuestion(DispatcherQueue, () => Content.XamlRoot),
                        },
                        progress)
                    : await _multiSftpCoordinator.RetryFailedDownloadAsync(
                        _lastMultiSftpSourcePath,
                        _lastMultiSftpDestinationPath,
                        leasedFailures,
                        (_lastMultiSftpOptions ?? CreateSftpTransferOptions(SftpConflictPolicy.Skip)) with
                        {
                            AskRestart = SftpConflictDialog.CreateRestartQuestion(DispatcherQueue, () => Content.XamlRoot),
                        },
                        progress);
                PersistMultiSftpBatch(_lastMultiSftpQueueJobId, _lastMultiSftpBatch);
                panel.CompleteSftpBatch(_lastMultiSftpBatch);
            }
            catch (Exception error)
            {
                Debug.WriteLine($"Failed-target SFTP retry failed: {error}");
                panel.ShowSftpStatus(
                    $"실패 서버 재시도를 시작하지 못했습니다: {error.Message}",
                    $"Could not retry failed servers: {error.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _multiSftpInProgress, 0);
                panel.SetSftpRunning(false);
                RefreshRecoveredSftpCount(panel);
            }
        }

        private async Task ResumePendingSftpTransferAsync(MultiCommandPanel panel)
        {
            if (Interlocked.CompareExchange(ref _multiSftpInProgress, 1, 0) != 0)
            {
                panel.ShowSftpStatus(
                    "이미 다중 SFTP 전송이 실행 중입니다.",
                    "A multi-server SFTP transfer is already running.");
                return;
            }

            panel.ResetSftpTargets();
            panel.SetSftpRunning(true, Helpers.Loc.T(
                "복원된 전송 대상을 확인합니다…",
                "Matching targets for the restored transfer…"));
            try
            {
                var job = _sftpTransferQueue.RecoverIncomplete().FirstOrDefault(item =>
                    item.Mode is SftpQueueMode.FanOut or SftpQueueMode.FanIn);
                if (job is null)
                {
                    panel.ShowSftpStatus(
                        "복원할 다중 전송이 없습니다.",
                        "There is no multi-server transfer to restore.");
                    return;
                }
                if (job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload &&
                    !File.Exists(job.SourcePath) && !Directory.Exists(job.SourcePath))
                {
                    panel.ShowSftpStatus(
                        "원본 로컬 파일 또는 폴더가 없어 재개할 수 없습니다.",
                        "The local source no longer exists, so the transfer cannot resume.");
                    return;
                }

                var retryIds = SftpTransferQueueStore.GetRetryTargetIds(job);
                var remotePath = job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                    ? job.DestinationPath
                    : job.SourcePath;
                var (available, _) = GetSelectedSftpTargets(remotePath);
                var targets = available
                    .Where(target => retryIds.Contains(target.PersistenceId))
                    .ToArray();
                if (targets.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "원래 대상과 일치하는 SSH 세션을 체크한 뒤 다시 재개하세요.",
                        "Check SSH sessions matching the original targets, then resume again.");
                    return;
                }

                var missing = retryIds.Count - targets.Length;
                _lastMultiSftpQueueJobId = job.Id;
                _lastMultiSftpSourcePath = job.SourcePath;
                _lastMultiSftpDestinationPath = job.DestinationPath;
                _lastMultiSftpOperation = job.Direction == sutty.Core.Sftp.SftpTransferDirection.Upload
                    ? MultiSftpOperation.Upload
                    : MultiSftpOperation.Download;
                var options = _lastMultiSftpOptions = job.Options with
                {
                    JobId = job.Id,
                    AskConflict = SftpConflictDialog.CreateAnswers(DispatcherQueue, () => Content.XamlRoot).DecideAsync,
                    AskRestart = SftpConflictDialog.CreateRestartQuestion(DispatcherQueue, () => Content.XamlRoot),
                };
                var progress = CreateMultiSftpProgress(panel, job.Id);
                using var leasedTargets = AcquireMultiSftpTargetLeases(
                    job.Id,
                    targets,
                    retryOnly: true);
                if (leasedTargets.Targets.Length == 0)
                {
                    panel.ShowSftpStatus(
                        "일치한 대상이 이미 실행 중이거나 더 이상 복원할 수 없습니다.",
                        "The matching targets are already running or are no longer recoverable.");
                    return;
                }

                missing = retryIds.Count - leasedTargets.Targets.Length;
                _lastMultiSftpBatch = _lastMultiSftpOperation == MultiSftpOperation.Upload
                    ? await _multiSftpCoordinator.UploadAsync(
                        job.SourcePath,
                        leasedTargets.Targets,
                        options,
                        progress)
                    : await _multiSftpCoordinator.DownloadAsync(
                        job.SourcePath,
                        job.DestinationPath,
                        leasedTargets.Targets,
                        options,
                        progress);
                PersistMultiSftpBatch(job.Id, _lastMultiSftpBatch);
                panel.CompleteSftpBatch(_lastMultiSftpBatch);
                // A failed server is already on show and must not be covered by "completed".
                if (missing > 0 && _lastMultiSftpBatch.IsSuccessful)
                {
                    panel.ShowSftpStatus(
                        $"현재 일치한 서버 전송 완료 · 나머지 {missing}개 대상은 복원 대기 중입니다.",
                        $"Matched servers completed · {missing} target(s) remain pending restore.");
                }
            }
            catch (Exception error)
            {
                Debug.WriteLine($"Restored SFTP transfer failed: {error}");
                panel.ShowSftpStatus(
                    $"복원된 전송을 재개하지 못했습니다: {error.Message}",
                    $"Could not resume the restored transfer: {error.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _multiSftpInProgress, 0);
                panel.SetSftpRunning(false);
                RefreshRecoveredSftpCount(panel);
            }
        }

        private (MultiSftpTarget[] Targets, int SelectedCount) GetSelectedSftpTargets(
            string remotePath)
        {
            var selected = MultiGrid.GetTargetSlots();
            var targets = selected
                .Select(slot => slot.CreateSftpTarget(remotePath))
                .OfType<MultiSftpTarget>()
                .GroupBy(target => target.PersistenceId, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToArray();
            return (targets, selected.Count);
        }

        private MultiSftpTargetLeaseBatch AcquireMultiSftpTargetLeases(
            string jobId,
            IReadOnlyCollection<MultiSftpTarget> targets,
            bool retryOnly)
        {
            var claimedTargets = new List<MultiSftpTarget>(targets.Count);
            var leases = new List<IDisposable>(targets.Count);
            try
            {
                foreach (var target in targets)
                {
                    var acquired = retryOnly
                        ? _sftpTransferQueue.TryAcquireRetryTargetLease(
                            jobId,
                            target.PersistenceId,
                            _multiSftpTargetLeaseOwnerToken,
                            out var lease)
                        : _sftpTransferQueue.TryAcquireTargetLease(
                            jobId,
                            target.PersistenceId,
                            _multiSftpTargetLeaseOwnerToken,
                            out lease);
                    if (!acquired || lease is null)
                        continue;

                    leases.Add(lease);
                    var earlier = retryOnly
                        ? _sftpTransferQueue.Get(jobId)?.Targets.FirstOrDefault(item => item.Id == target.PersistenceId) : null;
                    claimedTargets.Add(target with
                    {
                        ExpectsPartial = earlier is not null && SftpTransferQueueStore.HasEarlierProgress(earlier),
                    });
                    // Establish the attempt synchronously under its execution lease.
                    // Posted Progress<T> callbacks are observations, never retry authority.
                    _sftpTransferQueue.UpdateTarget(jobId, target.PersistenceId, SftpQueueTargetState.Running);
                }

                return new MultiSftpTargetLeaseBatch([.. claimedTargets], leases);
            }
            catch
            {
                foreach (var lease in leases)
                    lease.Dispose();
                throw;
            }
        }

        private sealed class MultiSftpTargetLeaseBatch : IDisposable
        {
            private List<IDisposable>? _leases;

            public MultiSftpTargetLeaseBatch(
                MultiSftpTarget[] targets,
                List<IDisposable> leases)
            {
                Targets = targets;
                _leases = leases;
            }

            public MultiSftpTarget[] Targets { get; }

            public void Dispose()
            {
                var leases = Interlocked.Exchange(ref _leases, null);
                if (leases is null)
                    return;
                foreach (var lease in leases)
                    lease.Dispose();
            }
        }

        private static SftpQueuedJob CreateQueuedJob(
            SftpQueueMode mode,
            sutty.Core.Sftp.SftpTransferDirection direction,
            string sourcePath,
            string destinationPath,
            IReadOnlyCollection<MultiSftpTarget> targets,
            SftpTransferOptions options) => new()
        {
            Mode = mode,
            Direction = direction,
            SourcePath = sourcePath,
            DestinationPath = destinationPath,
            Options = options,
            State = SftpQueueJobState.Running,
            Targets = targets.Select(target => new SftpQueuedTarget
            {
                Id = target.PersistenceId,
                DisplayName = target.DisplayName,
                SourcePath = sourcePath,
                DestinationPath = destinationPath,
                State = SftpQueueTargetState.Pending,
            }).ToList(),
        };

        private IProgress<MultiSftpTargetStatus> CreateMultiSftpProgress(
            MultiCommandPanel panel,
            string? queueJobId)
        {
            var persisted = new Dictionary<string, (SftpTransferPhase? Phase, DateTimeOffset At)>();
            return new Progress<MultiSftpTargetStatus>(status =>
            {
                panel.UpdateSftpTarget(status);
                if (string.IsNullOrWhiteSpace(queueJobId)) return;
                var now = DateTimeOffset.UtcNow;
                var phase = status.TransferProgress?.Phase;
                if (status.State == MultiSftpTargetState.Transferring && phase is not null &&
                    persisted.TryGetValue(status.Target.PersistenceId, out var previous) &&
                    previous.Phase == phase && now - previous.At < TimeSpan.FromSeconds(1)) return;
                persisted[status.Target.PersistenceId] = (phase, now);

                var state = status.State switch
                {
                    MultiSftpTargetState.Transferring => SftpQueueTargetState.Running,
                    MultiSftpTargetState.Succeeded => SftpQueueTargetState.Succeeded,
                    MultiSftpTargetState.Failed => SftpQueueTargetState.Failed,
                    MultiSftpTargetState.Cancelled => SftpQueueTargetState.Cancelled,
                    _ => SftpQueueTargetState.Pending,
                };
                try
                {
                    _sftpTransferQueue.UpdateTarget(
                        queueJobId,
                        status.Target.PersistenceId,
                        state,
                        status.Result?.BytesTransferred ?? status.TransferProgress?.BytesTransferred ?? 0,
                        status.TransferProgress?.TotalBytes ?? 0,
                        status.Error,
                        phase: phase,
                        isProgressReport: true, result: status.Result);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                              ArgumentException or InvalidOperationException)
                {
                    Debug.WriteLine($"SFTP queue status persistence failed: {error.GetType().Name}");
                }
            });
        }

        private void PersistMultiSftpBatch(string? queueJobId, MultiSftpBatchResult batch)
        {
            if (string.IsNullOrWhiteSpace(queueJobId))
                return;
            foreach (var status in batch.Targets)
            {
                var state = status.State switch
                {
                    MultiSftpTargetState.Succeeded => SftpQueueTargetState.Succeeded,
                    MultiSftpTargetState.Failed => SftpQueueTargetState.Failed,
                    MultiSftpTargetState.Cancelled => SftpQueueTargetState.Cancelled,
                    MultiSftpTargetState.Transferring => SftpQueueTargetState.Interrupted,
                    _ => SftpQueueTargetState.Pending,
                };
                try
                {
                    _sftpTransferQueue.UpdateTarget(
                        queueJobId,
                        status.Target.PersistenceId,
                        state,
                        status.Result?.BytesTransferred ?? status.TransferProgress?.BytesTransferred ?? 0,
                        status.TransferProgress?.TotalBytes ?? 0,
                        status.Error,
                        phase: status.TransferProgress?.Phase, result: status.Result);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                              ArgumentException or InvalidOperationException)
                {
                    Debug.WriteLine($"SFTP final queue persistence failed: {error.GetType().Name}");
                }
            }
        }

        private void RefreshRecoveredSftpCount(MultiCommandPanel panel)
        {
            try
            {
                panel.SetRecoveredJobCount(_sftpTransferQueue.RecoverIncomplete().Count(item =>
                    item.Mode is SftpQueueMode.FanOut or SftpQueueMode.FanIn));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"SFTP queue recovery failed: {error.GetType().Name}");
                panel.SetRecoveredJobCount(0);
            }
        }

        private async Task<SftpTransferOptions?> ConfirmMultiSftpTransferAsync(
            IReadOnlyCollection<MultiSftpTarget> targets,
            sutty.Core.Sftp.SftpTransferDirection direction,
            string sourcePath,
            string destinationPath)
        {
            var configuredPolicy = SftpTransferOptions.ParseConflictPolicy(
                SettingsService.Current.SftpConflictPolicy);
            var content = new StackPanel { Spacing = 9 };
            var isUpload = direction == sutty.Core.Sftp.SftpTransferDirection.Upload;
            content.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(
                    $"{targets.Count}개 서버에 {(isUpload ? "업로드" : "다운로드")}합니다. 대상을 확인하세요.",
                    $"{(isUpload ? "Upload to" : "Download from")} {targets.Count} server(s). Review the targets."),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(
                    $"원본: {sourcePath}{Environment.NewLine}대상: {destinationPath}",
                    $"Source: {sourcePath}{Environment.NewLine}Destination: {destinationPath}"),
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11,
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(
                    "선택된 서버 (최대 16개)",
                    "Selected servers (up to 16)"),
                FontSize = 11,
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
            });
            content.Children.Add(new TextBlock
            {
                Text = string.Join(Environment.NewLine, targets.Select(target => $"• {target.DisplayName}")),
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11,
                MaxHeight = 180,
                TextWrapping = TextWrapping.Wrap,
            });

            content.Children.Add(new TextBlock
            {
                Text = configuredPolicy == SftpConflictPolicy.Ask
                    ? Helpers.Loc.T("같은 이름이 이미 있는 서버에서만 처리 방법을 묻습니다.",
                        "You are asked only where the name already exists.")
                    : Helpers.Loc.T(
                        $"충돌 정책: {DescribeConflictPolicy(configuredPolicy, korean: true)}",
                        $"Conflict policy: {DescribeConflictPolicy(configuredPolicy, korean: false)}"),
                FontSize = 11,
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                TextWrapping = TextWrapping.Wrap,
            });

            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = Helpers.Loc.T("다중 SFTP 전송 확인", "Confirm multi-server SFTP transfer"),
                Content = content,
                PrimaryButtonText = Helpers.Loc.T(
                    $"{targets.Count}개 서버에서 시작",
                    $"Start on {targets.Count} servers"),
                CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary)
                return null;

            return CreateSftpTransferOptions(SftpConflictDialog.RequestPolicy) with
            {
                AskConflict = SftpConflictDialog.CreateAnswers(DispatcherQueue, () => Content.XamlRoot).DecideAsync,
            };
        }

        private static string DescribeConflictPolicy(SftpConflictPolicy policy, bool korean) => policy switch
        {
            SftpConflictPolicy.Overwrite => korean ? "안전하게 덮어쓰기" : "Safely overwrite",
            SftpConflictPolicy.Skip => korean ? "기존 파일 건너뛰기" : "Skip existing files",
            SftpConflictPolicy.Rename => korean ? "새 이름으로 저장" : "Keep both with a new name",
            SftpConflictPolicy.NewerOnly => korean ? "새 파일일 때만 교체" : "Replace only when source is newer",
            _ => korean ? "매번 확인" : "Ask every time",
        };

        private static SftpTransferOptions CreateSftpTransferOptions(SftpConflictPolicy conflictPolicy)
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

        private sealed record BroadcastTarget(
            MultiSlotVm Slot, ISshSession? Session, LocalTerminalView? LocalView,
            BroadcastCommandMode Mode, string Identity, string Title, string TabSuffix, string? Encoding)
        {
            public string CommandHeader(string command) =>
                TabSuffix.Length == 0 ? $"$ {command}" : $"{Title} · {Identity}\n$ {command}";
        }

        private void RequestBroadcastCancellation()
        {
            if (_broadcastCancellation is not { } cancellation) return;
            _broadcastCancellationNotification = Task.WhenAll(
                _broadcastCancellationNotification, ObserveBroadcastCancellationAsync(cancellation));
        }

        private static async Task ObserveBroadcastCancellationAsync(CancellationTokenSource cancellation)
        {
            try { await cancellation.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { /* The batch already released its cancellation owner. */ }
            catch (Exception error) { Debug.WriteLine($"Broadcast cancellation callback failed: {error.GetType().Name}"); }
        }

        private static async Task DisposeBroadcastCancellationAsync(
            CancellationTokenSource cancellation, Task notification)
        {
            await notification.ConfigureAwait(false);
            cancellation.Dispose();
        }

        private async Task BroadcastFromPanelAsync(MultiCommandPanel panel, BroadcastCommandSubmission submission)
        {
            if (Interlocked.CompareExchange(ref _broadcastInProgress, 1, 0) != 0)
            {
                panel.ShowBroadcastStatus(Helpers.Loc.T(
                    "이미 다른 브로드캐스트가 실행 중입니다.",
                    "Another broadcast is already running."));
                return;
            }

            var status = Helpers.Loc.T("실행하지 않았습니다. 초안을 유지합니다.", "Not executed. Draft retained.");
            var cancellation = new CancellationTokenSource();
            _broadcastCancellation = cancellation;
            panel.SetBroadcastRunning(true, Helpers.Loc.T("대상과 명령 확인 중…", "Reviewing targets and command…"));
            try
            {
                status = await BroadcastAsync(panel, submission, cancellation.Token) ?? status;
            }
            catch (Exception error)
            {
                Debug.WriteLine($"Broadcast batch failed: {error}");
                status = Helpers.Loc.T("일괄 실행을 끝내지 못했습니다. 대상별 결과를 확인하세요.",
                    "Broadcast did not finish. Check each target's result.");
            }
            finally
            {
                _broadcastCancellation = null;
                var cancellationNotification = _broadcastCancellationNotification;
                _broadcastCancellationNotification = Task.CompletedTask;
                _ = DisposeBroadcastCancellationAsync(cancellation, cancellationNotification);
                Interlocked.Exchange(ref _broadcastInProgress, 0);
                if (!_windowClosing) panel.SetBroadcastRunning(false, status);
            }
        }

        // Freeze identities before any dialog. Selection/page/tab changes cannot add targets.
        private async Task<string?> BroadcastAsync(
            MultiCommandPanel panel, BroadcastCommandSubmission submission, CancellationToken cancellationToken)
        {
            var command = submission.Command;
            var selected = MultiGrid.GetTargetSlots();
            if (string.IsNullOrWhiteSpace(command) || command.Contains('\0'))
                return Helpers.Loc.T("명령이 비어 있거나 NUL 문자를 포함합니다. 초안을 확인하세요.",
                    "The command is empty or contains NUL. Check the retained draft.");
            if (selected.Count == 0)
            {
                var dialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("대상 세션 없음", "No target sessions"),
                    Content = Helpers.Loc.T(
                        "체크된 대상이 없습니다. 연결된 SSH 또는 실행 중인 터미널을 선택하세요.",
                        "No targets are checked. Select connected SSH sessions or running terminals."),
                    CloseButtonText = Helpers.Loc.T("확인", "OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await dialog.ShowThemedAsync();
                return null;
            }

            if (selected.Any(slot => !slot.CanBroadcast))
                return Helpers.Loc.T("연결 상태가 바뀌었습니다. 대상을 다시 선택하세요. 실행하지 않았습니다.",
                    "Connection state changed. Select targets again. Nothing was executed.");

            var selectedTargets = selected.Select(slot => new BroadcastTarget(
                slot, slot.View?.Session, slot.LocalView, slot.ExecutionMode,
                slot.HostText, slot.DisplayTitle, slot.TabSuffix, slot.View?.EncodingName)).ToArray();
            var targets = BroadcastCommandExecution.SelectTargets(selectedTargets, target => target.Session?.Info).ToArray();
            var skipped = selectedTargets.Except(targets).ToArray();
            var terminalInputCount = targets.Count(target => target.Mode == BroadcastCommandMode.TerminalInput);
            var sshExecCount = targets.Length - terminalInputCount;
            var review = new StackPanel { Spacing = 12 };
            var border = Helpers.ThemeResources.Brush(Root, "CardBorder");
            var muted = Helpers.ThemeResources.Brush(Root, "TextMuted");
            review.Children.Add(new Border
            {
                Background = Helpers.ThemeResources.Brush(Root, "AppBg"),
                BorderBrush = border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Child = new TextBlock
                {
                    Text = command, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                },
            });
            var rows = new StackPanel();
            foreach (var target in targets)
            {
                var ssh = target.Mode == BroadcastCommandMode.SshExec;
                var row = new Grid
                {
                    ColumnSpacing = 10, Padding = new Thickness(12, 8, 12, 8),
                    BorderBrush = border, BorderThickness = new Thickness(0, rows.Children.Count == 0 ? 0 : 1, 0, 0),
                };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
                {
                    Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center,
                    Fill = Helpers.ThemeResources.Brush(Root, ssh ? "StatusGreen" : "StatusAmber"),
                });
                var name = new TextBlock
                {
                    Text = target.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Center,
                };
                var address = new TextBlock
                {
                    Text = target.Identity, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 11, Foreground = muted, TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Center,
                };
                var mode = new TextBlock
                {
                    Text = ssh ? "SSH" : Helpers.Loc.T("터미널 입력", "Terminal input"),
                    FontSize = 11, Foreground = muted, VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(name, 1);
                Grid.SetColumn(address, 2);
                Grid.SetColumn(mode, 3);
                row.Children.Add(name);
                row.Children.Add(address);
                row.Children.Add(mode);
                rows.Children.Add(row);
            }
            review.Children.Add(new Border
            {
                BorderBrush = border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = rows,
            });
            if (sshExecCount > 0)
            {
                review.Children.Add(new TextBlock
                {
                    Text = Helpers.Loc.T(
                        "각 서버의 기본 폴더에서 새로 실행합니다. 터미널에서 이동한 폴더와 환경 변수, sudo 상태는 이어지지 않습니다.\n취소해도 서버에서 이미 시작한 작업은 끝나지 않을 수 있습니다.",
                        "Each server starts in its default folder without the terminal’s current folder, environment variables or sudo state.\nCancelling may leave work running on the server."),
                    FontSize = 12, Foreground = muted, TextWrapping = TextWrapping.Wrap,
                });
            }
            if (skipped.Length > 0)
            {
                review.Children.Add(new TextBlock
                {
                    Text = Helpers.Loc.T(
                        $"같은 계정·호스트·포트·경로의 SSH 탭은 첫 번째 탭에서 한 번만 실행합니다. 제외한 탭 {skipped.Length}개",
                        $"SSH runs once per user, host, port and route using the first selected tab. Skipped {skipped.Length} duplicate tab(s)."),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Helpers.ThemeResources.Brush(Root, "StatusAmber"),
                });
            }
            CheckBox? terminalInputConsent = null;
            if (terminalInputCount > 0)
            {
                review.Children.Add(new TextBlock
                {
                    Text = Helpers.Loc.T(
                        "터미널에는 명령과 Enter, 출력 범위를 표시하는 echo 명령을 직접 보냅니다. 편집기나 암호 입력창에 입력될 수 있으니 대상과 셸 프롬프트를 확인하세요. 종료 코드는 알 수 없습니다. 취소 시 Ctrl+C를 보낼 수 있지만 작업이 계속될 수 있습니다.",
                        "Terminal input sends the command, Enter, and surrounding echo output markers to the foreground program. In vim, top, or an authentication prompt, that program may receive the input. Verify the actual remote server and shell prompt yourself. Exit codes are unavailable. Cancellation may send Ctrl+C and does not guarantee termination."),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Helpers.ThemeResources.Brush(Root, "StatusAmber"),
                });
                terminalInputConsent = new CheckBox
                {
                    IsChecked = false,
                    Content = new TextBlock
                    {
                        Text = Helpers.Loc.T(
                            $"터미널 {terminalInputCount}개의 대상과 셸 프롬프트를 확인했습니다. 이번 직접 입력에 동의합니다.",
                            $"I checked the shell prompt and target of all {terminalInputCount} selected terminals and approve this input transmission."),
                        TextWrapping = TextWrapping.Wrap,
                    },
                };
                review.Children.Add(terminalInputConsent);
            }
            var preview = new ContentDialog
            {
                Title = terminalInputCount == 0
                    ? Helpers.Loc.T($"{targets.Length}개 서버에서 실행할까요?", targets.Length == 1 ? "Run on 1 server?" : $"Run on {targets.Length} servers?")
                    : Helpers.Loc.T($"{targets.Length}개 대상에 보낼까요?", targets.Length == 1 ? "Send to 1 target?" : $"Send to {targets.Length} targets?"),
                Content = new ScrollViewer { Content = review, MaxHeight = 440,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                PrimaryButtonText = terminalInputCount == 0
                    ? Helpers.Loc.T($"{targets.Length}개 서버에서 실행", targets.Length == 1 ? "Run on 1 server" : $"Run on {targets.Length} servers")
                    : Helpers.Loc.T($"{targets.Length}개 대상에 보내기", targets.Length == 1 ? "Send to 1 target" : $"Send to {targets.Length} targets"),
                CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Close,
                IsPrimaryButtonEnabled = terminalInputCount == 0,
                XamlRoot = Content.XamlRoot,
            };
            if (terminalInputConsent is { } consent)
            {
                consent.Checked += (_, _) => preview.IsPrimaryButtonEnabled = true;
                consent.Unchecked += (_, _) => preview.IsPrimaryButtonEnabled = false;
            }
            if (await preview.ShowThemedAsync() != ContentDialogResult.Primary) return null;
            var terminalInputApproved = terminalInputConsent?.IsChecked == true;
            if (terminalInputCount > 0 && !terminalInputApproved) return null;

            if (_windowClosing || cancellationToken.IsCancellationRequested ||
                targets.Any(target => target.Mode == BroadcastCommandMode.SshExec
                    ? target.Session?.State != SessionState.Connected || target.Slot.View is null ||
                      !ReferenceEquals(target.Slot.View.Session, target.Session) ||
                      !_sessionWorkspaces.ContainsKey(target.Slot.View)
                    : target.LocalView?.Terminal.TerminalState != TerminalState.Open ||
                      !ReferenceEquals(target.Slot.LocalView, target.LocalView) ||
                      !OpenTabs.Any(tab => ReferenceEquals(tab.DataContext, target.LocalView))))
                return Helpers.Loc.T("대상이 닫혔거나 연결 상태가 바뀌었습니다. 실행하지 않았습니다. 초안을 유지합니다.",
                    "A target closed or its connection changed. Nothing was executed. Draft retained.");

            panel.ApproveBroadcast(submission);
            foreach (var target in skipped)
            {
                target.Slot.SetResult(Helpers.Loc.T("중복 SSH · 실행 제외", "Duplicate SSH · skipped"));
                target.Slot.LastOutput = "";
            }
            panel.ShowBroadcastStatus(Helpers.Loc.T($"승인한 대상 {targets.Length}개 실행 중 · 끝나거나 취소할 때까지 대기",
                $"Running on {targets.Length} approved targets · waiting until they finish or you cancel"));
            foreach (var target in targets)
            {
                target.Slot.LastOutput = target.CommandHeader(command);
                target.Slot.SetResult(Helpers.Loc.T("대기", "waiting"));
            }
            var outcomes = await Task.WhenAll(targets.Select(target => RunBroadcastOnTargetAsync(
                target, command, terminalInputApproved, cancellationToken)));
            var succeeded = outcomes.Count(outcome => outcome == BroadcastCommandOutcome.Completed);
            var failed = outcomes.Count(outcome => outcome == BroadcastCommandOutcome.Failed);
            var notStarted = outcomes.Count(outcome => outcome == BroadcastCommandOutcome.NotStarted);
            var unknown = outcomes.Length - succeeded - failed - notStarted;
            panel.ShowBroadcastCounts(succeeded, failed, notStarted, unknown, skipped.Length);
            return Helpers.Loc.T("자동으로 다시 실행하지 않습니다.", "Commands will not run again automatically.");
        }

        private static async Task<BroadcastCommandOutcome> RunBroadcastOnTargetAsync(
            BroadcastTarget target, string command, bool terminalInputApproved, CancellationToken cancellationToken)
        {
            var slot = target.Slot;
            // Only this target reads it otherwise. The others get the command.
            if (target.Session is not null && !new sutty.Core.Terminal.TerminalTextEncoding(target.Encoding).TryEncode(command, out _))
            {
                slot.SetResult(Helpers.Loc.T("미실행", "Not started"));
                slot.LastOutput = $"{target.CommandHeader(command)}\n\n" + Helpers.Loc.T(
                    $"{target.Encoding} 인코딩으로 쓸 수 없는 문자가 있어 보내지 않았습니다.",
                    $"Not sent: it has characters that {target.Encoding} cannot write.");
                return BroadcastCommandOutcome.NotStarted;
            }
            slot.SetResult(Helpers.Loc.T("실행 중", "Running"));
            var result = await BroadcastCommandExecution.RunApprovedAsync(
                token => target.Session is { } session
                    ? session.ExecuteCommandAsync(command, token, target.Encoding)
                    : target.LocalView!.RunExternalCommandDetailedAsync(command, token),
                target.Mode, terminalInputApproved, cancellationToken);
            slot.SetResult(result.Outcome switch
            {
                BroadcastCommandOutcome.NotStarted => Helpers.Loc.T("미실행", "not started"),
                BroadcastCommandOutcome.Completed => Helpers.Loc.T("✓ 성공", "✓ Success"),
                BroadcastCommandOutcome.CompletedWithoutExitCode => Helpers.Loc.T("종료 코드 미확인", "Exit code unknown"),
                BroadcastCommandOutcome.Failed => Helpers.Loc.T("실패", "Failed") +
                    (result.Execution?.ExitCode is int exitCode ? $" · exit {exitCode}" : $" · {result.Execution?.ExitSignal}"),
                BroadcastCommandOutcome.CancellationRequested => Helpers.Loc.T("취소 요청 · 종료 미확인", "cancellation requested · termination unknown"),
                _ when target.Session is { } ended && ended.State != SessionState.Connected ||
                       target.LocalView is { } closed && closed.Terminal.TerminalState != TerminalState.Open =>
                    Helpers.Loc.T("연결 끊김 · 종료 미확인", "disconnected · termination unknown"),
                _ => Helpers.Loc.T("응답 불명 · 확인 필요", "response unknown · check target"),
            }, result.Outcome);
            var output = result.Execution?.CombinedOutput ?? result.Error ?? "";
            if (result.Outcome is BroadcastCommandOutcome.ResponseUnknown or BroadcastCommandOutcome.CancellationRequested)
                output += "\n" + Helpers.Loc.T(
                    "대기를 끝냈지만 작업 종료는 확인되지 않았습니다. 대상 서버·터미널에서 결과를 확인한 뒤 다음 실행을 결정하세요. 자동 재실행하지 않습니다.",
                    "Stopped waiting; termination is unconfirmed. Check the target server or terminal before deciding to run again. No automatic replay.");
            if (string.IsNullOrWhiteSpace(output)) output = Helpers.Loc.T("(출력 없음)", "(no output)");
            if (output.Length > BroadcastOutputPreviewLimit)
                output = output[..BroadcastOutputPreviewLimit] + "\n" + Helpers.Loc.T("[출력 잘림]", "[output truncated]");
            slot.LastOutput = $"{target.CommandHeader(command)}\n\n{output}";
            return result.Outcome;
        }

        private async Task RunCommandOnActiveSessionAsync(string command)
        {
            // Capture the visible pane once. Never retarget a pending write or open a runner.
            if (_windowClosing || !_navigation.IsGlobalPageOpen(AppGlobalPage.Commands)) return;
            var target = SelectedTab?.DataContext;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                if (target is LocalTerminalView local)
                    await local.SendCommandLineAsync(command, timeout.Token);
                else if (target is SessionView ssh)
                    await ssh.SendCommandLineAsync(command, timeout.Token);
                else
                    throw new InvalidOperationException(Helpers.Loc.T(
                        "명령을 실행할 터미널을 먼저 선택하세요.", "Select a terminal first."));
            }
            catch (OperationCanceledException) { /* The selected shell closed. */ }
            catch (Exception error)
            {
                if (_windowClosing) return;
                await new ContentDialog
                {
                    Title = Helpers.Loc.T("명령 실행 실패", "Command failed"),
                    Content = error.Message,
                    CloseButtonText = Helpers.Loc.T("확인", "OK"),
                    XamlRoot = Content.XamlRoot,
                }.ShowThemedAsync();
            }
        }

        // ── 세션 탭 ──

        /// <summary>현재 선택된 탭의 세션. 없으면 null.</summary>
        private SessionView? ActiveSessionView =>
            SelectedTab?.DataContext as SessionView;

        private ISshSession? ActiveSession => ActiveSessionView?.Session;

        // The terminal WebView routes shortcuts from its own focused element. It also
        // knows whether the PTY is currently running an alternate-screen application.
        private bool TerminalRendererHasFocus()
        {
            var focused = FocusManager.GetFocusedElement(Root.XamlRoot) as DependencyObject;
            for (var element = focused;
                 element is not null;
                 element = VisualTreeHelper.GetParent(element))
            {
                // While WinUI keeps the keyboard for startup, it also owns app shortcuts.
                if (element is TerminalRendererControl) return !ReferenceEquals(element, focused);
            }
            return false;
        }

        private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            var controlDown = IsKeyDown(Windows.System.VirtualKey.Control);
            var altDown = IsKeyDown(Windows.System.VirtualKey.Menu);
            var shortcutNumber = ShortcutNumber(e.Key);
            // This runs before the Alt+number accelerator of the same key press. A held key
            // must not open and close a panel over and over.
            _repeatingKey = e.KeyStatus.WasKeyDown ? e.Key : Windows.System.VirtualKey.None;

            if ((controlDown || altDown) && !TerminalRendererHasFocus() &&
                TryHandlePaneShortcut(e, controlDown, altDown))
            {
                e.Handled = true;
                return;
            }

            if (controlDown && !altDown && !IsKeyDown(Windows.System.VirtualKey.Shift) &&
                !TerminalRendererHasFocus())
            {
                if (shortcutNumber is int tabNumber)
                {
                    if (e.KeyStatus.WasKeyDown || SelectTabWithShortcut(tabNumber))
                    {
                        e.Handled = true;
                    }
                    return;
                }

                if (e.Key == Windows.System.VirtualKey.T)
                {
                    e.Handled = true;
                    if (!e.KeyStatus.WasKeyDown) ShowNewTabMenu();
                    return;
                }

                // Win32 VK_OEM_COMMA. VirtualKey does not expose a named comma member.
                if ((int)e.Key == 0xBC)
                {
                    e.Handled = true;
                    if (!e.KeyStatus.WasKeyDown) OpenSettingWindow();
                }
                return;
            }

            // Ctrl+N, Ctrl+W and Ctrl+R are shell keys, so these three also need Shift.
            if (controlDown && !altDown && IsKeyDown(Windows.System.VirtualKey.Shift) &&
                !IsKeyDown(Windows.System.VirtualKey.LeftWindows) &&
                !IsKeyDown(Windows.System.VirtualKey.RightWindows) &&
                !TerminalRendererHasFocus())
            {
                TerminalAppShortcutAction? action = e.Key switch
                {
                    Windows.System.VirtualKey.N => TerminalAppShortcutAction.NewSshConnection,
                    Windows.System.VirtualKey.W => TerminalAppShortcutAction.CloseTab,
                    Windows.System.VirtualKey.R => TerminalAppShortcutAction.Reconnect,
                    _ => null,
                };
                if (action is { } tabAction)
                {
                    e.Handled = true;
                    if (!e.KeyStatus.WasKeyDown)
                        HandleTerminalAppShortcut(new TerminalAppShortcutRequest(tabAction));
                }
            }
        }

        private void NavigationKeyboardAccelerator_Invoked(
            KeyboardAccelerator sender,
            KeyboardAcceleratorInvokedEventArgs args)
        {
            if (TerminalRendererHasFocus()) return;
            args.Handled = true;
            if (_repeatingKey == sender.Key || ShortcutNumber(sender.Key) is not int navigationNumber)
                return;

            NavigateWithAccelerator(navigationNumber);
        }

        private void NavigateWithAccelerator(int navigationNumber)
        {

            if (NavigationService.TryGetGlobalPageForAccelerator(navigationNumber, out var page))
            {
                // The same shortcut closes the page it opened, judged by what is on screen
                // now: a page opened with the mouse closes the same way. Without an open
                // tab there is no terminal to return to and Home stays.
                if (_navigation.IsGlobalPageOpen(page))
                {
                    CloseGlobalPage();
                    return;
                }

                SelectNavigationItem(page.ToString());
                if (page == AppGlobalPage.Hosts && RightPanel.Content is Border { Child: HostListPanel hosts })
                {
                    var revision = _navigation.Revision;
                    // Move keyboard input off WebView2 even while the search template loads.
                    RightPanel.Focus(FocusState.Programmatic);
                    // Finish inserting the panel before the next queued keystroke.
                    RightPanel.UpdateLayout();
                    hosts.FocusSearch(() => !_windowClosing && revision == _navigation.Revision &&
                        _navigation.IsGlobalPageOpen(AppGlobalPage.Hosts) && RightPanelHost.Visibility == Visibility.Visible);
                }
                else if (page == AppGlobalPage.Assistant && RightPanel.Content is ChatWorkspace chat)
                {
                    // As for Hosts: the question gets the keyboard, not the shell behind it.
                    var revision = _navigation.Revision;
                    RightPanel.Focus(FocusState.Programmatic);
                    RightPanel.UpdateLayout();
                    chat.FocusQuestion(() => !_windowClosing && revision == _navigation.Revision &&
                        _navigation.IsGlobalPageOpen(AppGlobalPage.Assistant) && RightPanelHost.Visibility == Visibility.Visible);
                }
                // The control that had the keyboard is gone with its panel or covered by the new page.
                // WinUI would give the keyboard to the first control of the window, where Enter opens Home.
                else if (page == AppGlobalPage.Settings)
                    FullPageHost.Focus(FocusState.Programmatic);
                else if (page == AppGlobalPage.MultiCommand || !TerminalRendererHasFocus())
                    RightPanel.Focus(FocusState.Programmatic);
                return;
            }

            if (SelectedTab?.DataContext is SessionView sessionView &&
                _sessionWorkspaces.TryGetValue(sessionView, out var workspace) &&
                NavigationService.TryGetSessionSectionForAccelerator(
                    navigationNumber,
                    out var section))
            {
                ActivateWorkspace(workspace, section);
                // The previous page can still own focus until WinUI finishes showing the pane.
                // Repeating Alt+9 should leave an already focused file control alone.
                QueueActivePaneFocus(force: section == SessionWorkspaceSection.Terminal);
                return;
            }

            // Without an SSH workspace, Files is the Transfers page: it follows the folder of
            // the selected local shell. Like Alt+9 on an SSH tab, a second press keeps it open.
            if (navigationNumber == 9)
            {
                if (!_navigation.IsGlobalPageOpen(AppGlobalPage.Transfers))
                    SelectNavigationItem(AppGlobalPage.Transfers.ToString());
                return;
            }

            // Alt+8 still returns to a selected local terminal.
            if (navigationNumber == 8 && SelectedTab is not null)
            {
                ActivateSelectedSession();
                UpdateSessionArea();
                if (SelectedTab?.DataContext is LocalTerminalView)
                    QueueActivePaneFocus(force: true);
            }
        }

        private void TerminalView_AppShortcutRequested(
            object? sender,
            TerminalAppShortcutRequest request)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => TerminalView_AppShortcutRequested(sender, request));
                return;
            }

            if (request.Action is >= TerminalAppShortcutAction.FocusLeft and <= TerminalAppShortcutAction.FocusDown)
            {
                var source = sender switch
                {
                    SessionView ssh => ssh.ChatTerminal,
                    LocalTerminalView local => local.ChatTerminal,
                    _ => null,
                };
                if (source == null || !source.BeginMove(ActiveTerminal())) return;
                HandleTerminalAppShortcut(request);
                var revision = _navigation.Revision;
                if (ActiveTerminal() is { } target)
                    source.RouteMoveKeys(target, () =>
                        !_tabDrag.IsActive && revision == _navigation.Revision ? ActiveTerminal() : null);
                return;
            }
            if (request.AppliesTo(sender, SelectedTab?.DataContext)) HandleTerminalAppShortcut(request);
        }

        private void HandleTerminalAppShortcut(TerminalAppShortcutRequest request)
        {
            switch (request.Action)
            {
                case TerminalAppShortcutAction.Navigate:
                    NavigateWithAccelerator(request.Number);
                    break;
                case TerminalAppShortcutAction.SelectTab:
                    SelectTabWithShortcut(request.Number);
                    break;
                case TerminalAppShortcutAction.NewTab:
                    ShowNewTabMenu();
                    break;
                case TerminalAppShortcutAction.Settings:
                    OpenSettingWindow();
                    break;
                case TerminalAppShortcutAction.SplitPane:
                    SplitActivePane(PaneSplitDirection.Right);
                    break;
                case TerminalAppShortcutAction.SplitPaneDown:
                    SplitActivePane(PaneSplitDirection.Down);
                    break;
                case TerminalAppShortcutAction.FocusLeft:
                    FocusNeighbor(PaneFocusDirection.Left);
                    break;
                case TerminalAppShortcutAction.FocusRight:
                    FocusNeighbor(PaneFocusDirection.Right);
                    break;
                case TerminalAppShortcutAction.FocusUp:
                    FocusNeighbor(PaneFocusDirection.Up);
                    break;
                case TerminalAppShortcutAction.FocusDown:
                    FocusNeighbor(PaneFocusDirection.Down);
                    break;
                case TerminalAppShortcutAction.MergePane:
                    MergeNewestPane();
                    break;
                case TerminalAppShortcutAction.NewSshConnection:
                    OpenNewSshConnection();
                    break;
                case TerminalAppShortcutAction.CloseTab:
                    CloseSelectedTabWithShortcut();
                    break;
                case TerminalAppShortcutAction.Reconnect:
                    // Settings or Multi Command covers the tab: leave a hidden session alone.
                    if (!_shellState.IsSessionContentVisible) break;
                    if (SelectedTab?.DataContext is LocalTerminalView telnet) telnet.RequestReconnect();
                    else ActiveSessionView?.RequestReconnect();
                    break;
            }
        }

        // Closes the tab the user is looking at, with the same prompts as its close button.
        private async void CloseSelectedTabWithShortcut()
        {
            if (!_shellState.IsSessionContentVisible || _tabDrag.IsActive || SelectedTab is not { } tab)
                return;
            await CloseShellTabAsync(tab, automatic: false);
        }

        /// <summary>
        /// Names a remote tab and keeps it current. The first host name the shell reports
        /// stays: a later title, such as one from a nested ssh, belongs to another machine.
        /// Returns the action that applies a changed saved name.
        /// </summary>
        private static Action FollowRemoteHost(
            TabViewItem tab, TextBlock label, TerminalRendererControl terminal,
            string endpoint, Func<string?> savedName)
        {
            string? remoteHost = null;
            void Apply()
            {
                var identity = Helpers.TerminalPathText.TabIdentity(endpoint, savedName(), remoteHost);
                label.Text = identity.Label;
                ToolTipService.SetToolTip(tab, identity.Tooltip);
                // The header is a panel, so a screen reader finds no name in it.
                AutomationProperties.SetName(tab, identity.Label);
            }

            // The renderer raises this on the UI thread and drops its handlers when it closes.
            terminal.TitleHostReceived += (_, host) =>
            {
                if (remoteHost is not null) return;
                remoteHost = host;
                Apply();
            };
            Apply();
            return Apply;
        }

        // Ctrl+1..8 count every tab of the window from the leftmost pane on, so a dragged tab takes
        // the number of its new place. Ctrl+9 is always the last tab.
        private bool SelectTabWithShortcut(int tabNumber)
        {
            var tabs = OpenTabs;
            var index = tabNumber == 9 ? tabs.Count - 1 : tabNumber - 1;
            if (index < 0 || index >= tabs.Count)
                return false;

            if (!ReferenceEquals(SelectedTab, tabs[index]))
            {
                ShowChosenTab(tabs[index]);
                // Put the new terminal on screen and give it the keyboard before the next queued
                // keystroke, which would otherwise reach neither tab (#172).
                PaneArea.UpdateLayout();
                FocusActivePane();
            }
            // The next key typed belongs to the tab just selected.
            QueueActivePaneFocus(force: true);
            return true;
        }

        private static int? ShortcutNumber(Windows.System.VirtualKey key)
        {
            var value = (int)key;
            if (value is >= 0x31 and <= 0x39)
                return value - 0x30;
            if (value is >= 0x61 and <= 0x69)
                return value - 0x60;
            return null;
        }

        private static bool IsKeyDown(Windows.System.VirtualKey key) =>
            Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(key)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        private void ShowNewTabMenu() => NewTabMenu.ShowAt(ActivePaneView.NewTabMenuAnchor);

        private void NewSshConnection_Click(object sender, RoutedEventArgs e) => OpenNewSshConnection();

        private void OpenNewSshConnection(bool clearDraft = false)
        {
            SelectNavigationItem("Home");
            if (clearDraft || _homeDashboard?.IsEditing == true) _homeDashboard?.NewSsh();
            // At once, so that the next key does not reach the shell. And again when the menu that
            // was used has closed and given the keyboard back to the shell.
            FocusQuickConnect();
            DispatcherQueue.TryEnqueue(FocusQuickConnect);
        }

        private void FocusQuickConnect()
        {
            var revision = _navigation.Revision;
            // As for Hosts and AI Chat: off WebView2 first, then finish inserting the panel.
            RightPanel.Focus(FocusState.Programmatic);
            RightPanel.UpdateLayout();
            _homeDashboard?.FocusQuickConnect(() => !_windowClosing && revision == _navigation.Revision &&
                _navigation.IsGlobalPageOpen(AppGlobalPage.Home) && RightPanelHost.Visibility == Visibility.Visible);
        }

        private void OpenSavedHost_Click(object sender, RoutedEventArgs e) =>
            SelectNavigationItem("Hosts");

        private async void OpenLocalPowerShell_Click(object sender, RoutedEventArgs e) =>
            await OpenLocalTerminalTabAsync();

        private async void OpenLocalCommandPrompt_Click(object sender, RoutedEventArgs e) =>
            await OpenLocalTerminalTabAsync(shellKind: LocalShellKind.CommandPrompt);

        private void ImportHosts_Click(object sender, RoutedEventArgs e)
        {
            SelectNavigationItem("Settings");
            CreateEmbeddedSettingsPanel().NavigateToSection("Connection");
        }

        /// <summary>
        /// Records an explicit command shortcut only after the tab limit allows
        /// it, then lets the tab own the direct ConPTY process lifetime.
        /// </summary>
        private async Task<bool> OpenLocalCommandLaunchTabAsync(LocalCommandLaunchRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            // Preserve the existing tab-limit explanation and avoid creating a
            // history row for a command that could not be handed to a tab.
            if (OpenTabs.Count >= MaxSessions)
                return await OpenLocalTerminalTabAsync(request.Plan);

            var history = sutty.Command.CommandLauncherStore.RecordAdHocLaunch(request.Plan, request.DisplayName);

            try
            {
                var opened = await OpenLocalTerminalTabAsync(request.Plan, history.Id);
                if (!opened)
                {
                    TryCompleteCommandLaunch(
                        history.Id,
                        sutty.Command.CommandLauncherLaunchOutcome.LaunchNotStarted);
                }
                return opened;
            }
            catch
            {
                TryCompleteCommandLaunch(
                    history.Id,
                    sutty.Command.CommandLauncherLaunchOutcome.LaunchNotStarted);
                throw;
            }
        }

        private async Task<bool> OpenLocalTerminalTabAsync(
            LocalTerminalLaunchPlan? launchPlan = null,
            long? commandHistoryId = null,
            LocalShellKind shellKind = LocalShellKind.PowerShell,
            Func<LocalTerminalView>? createView = null,
            bool launchOwned = false,
            WorkspaceRestore<TabViewItem>? restore = null)
        {
            if (OpenTabs.Count >= MaxSessions)
            {
                var limitDialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("탭 개수 제한", "Tab limit"),
                    Content = Helpers.Loc.T(
                        $"탭은 최대 {MaxSessions}개까지 열 수 있습니다. 탭을 닫고 다시 시도하세요.",
                        $"You can open up to {MaxSessions} tabs. Close a tab and try again."),
                    CloseButtonText = Helpers.Loc.T("확인", "OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await ShowConnectionDialogAsync(limitDialog);
                return false;
            }

            var view = createView is not null
                ? createView()
                : launchPlan is null
                ? new LocalTerminalView(shellKind)
                : new LocalTerminalView(launchPlan);
            view.AppShortcutRequested += TerminalView_AppShortcutRequested;
            if (view.IsTelnet) view.ReconnectRequested += async (_, _) => await ReconnectTelnetAsync(view);
            if (commandHistoryId is > 0)
                TrackCommandLaunchLifecycle(view, commandHistoryId.Value);
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = Helpers.ThemeResources.Brush(Root, "StatusIdle"),
            };
            var metadata = new TextBlock
            {
                // A Telnet tab shows its host name and address. The protocol is in the tab's own header.
                Text = view.IsTelnet ? "" : Environment.MachineName,
                Visibility = view.IsTelnet ? Visibility.Collapsed : Visibility.Visible,
                FontSize = 11,
                Foreground = Helpers.ThemeResources.Brush(Root, "TextFaint"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(dot);
            var title = new TextBlock
            {
                Text = view.DisplayTitle,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 240,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            header.Children.Add(title);
            header.Children.Add(metadata);

            void UpdateStatusDot(TerminalState state) =>
                dot.Fill = Helpers.ThemeResources.Brush(Root, state switch
                {
                    TerminalState.Open => "StatusGreen",
                    TerminalState.Opening => "StatusAmber",
                    TerminalState.Failed => "StatusRed",
                    _ => "StatusIdle",
                });

            dot.ActualThemeChanged += (_, _) => UpdateStatusDot(view.Terminal.TerminalState);
            metadata.ActualThemeChanged += (_, _) =>
                metadata.Foreground = Helpers.ThemeResources.Brush(Root, "TextFaint");
            view.Terminal.TerminalStateChanged += (_, state) =>
                DispatcherQueue.TryEnqueue(() => UpdateStatusDot(state));

            var tab = new TabViewItem
            {
                Header = header,
                Content = NewTabDragIdentity(),
                IsClosable = true,
                DataContext = view,
                Margin = SessionTabSpacing,
            };
            tab.Tapped += SessionTab_Tapped;
            if (view.IsTelnet)
                FollowRemoteHost(tab, title, view.ChatTerminal, view.DisplayTitle,
                    () => Helpers.TerminalPathText.CustomName(view.TelnetConnection?.DisplayName, "", view.TelnetConnection?.Host ?? ""));
            else
            {
                ToolTipService.SetToolTip(tab, view.DisplayTitle);
                AutomationProperties.SetName(tab, $"{title.Text} {metadata.Text}");
            }

            AddTab(tab, view.ChatTerminal, restore);
            view.ChatTerminal.PasteRequested += Terminal_PasteRequested;
            // Set before the terminal starts: when the caller's only tab ends or is
            // closed, the window closes instead of falling back to a local shell.
            if (launchOwned) AdoptLaunchTab(tab);
            TrackShellTabLifetime(tab);
            SyncPanes();
            if (ReferenceEquals(SelectedTab, tab)) SwitchSelectedSession();
            UpdateSessionArea();
            ApplyStartupRightPanelState();
            await view.StartAsync();
            QueueWorkspaceSnapshot();
            return true;
        }

        private static void TrackCommandLaunchLifecycle(LocalTerminalView view, long historyId)
        {
            var hasStarted = 0;
            EventHandler<TerminalState>? stateHandler = null;
            stateHandler = (_, state) =>
            {
                switch (state)
                {
                    case TerminalState.Open:
                        Interlocked.Exchange(ref hasStarted, 1);
                        TryCompleteCommandLaunch(
                            historyId,
                            sutty.Command.CommandLauncherLaunchOutcome.Started);
                        break;
                    case TerminalState.Failed:
                        TryCompleteCommandLaunch(
                            historyId,
                            sutty.Command.CommandLauncherLaunchOutcome.Failed);
                        view.Terminal.TerminalStateChanged -= stateHandler;
                        break;
                    case TerminalState.Closed:
                        TryCompleteCommandLaunch(
                            historyId,
                            Volatile.Read(ref hasStarted) == 1
                                ? sutty.Command.CommandLauncherLaunchOutcome.Exited
                                : sutty.Command.CommandLauncherLaunchOutcome.Cancelled);
                        view.Terminal.TerminalStateChanged -= stateHandler;
                        break;
                }
            };
            view.Terminal.TerminalStateChanged += stateHandler;
        }

        private static void TryCompleteCommandLaunch(
            long historyId,
            sutty.Command.CommandLauncherLaunchOutcome outcome)
        {
            try
            {
                _ = sutty.Command.CommandLauncherStore.CompleteLaunch(historyId, outcome);
            }
            catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or
                                          UnauthorizedAccessException or InvalidOperationException)
            {
                Debug.WriteLine($"Command launcher history update failed: {error.GetType().Name}");
            }
        }

        private async Task OpenSessionTabAsync(
            SshConnectionInfo info, bool launchOwned = false, WorkspaceRestore<TabViewItem>? restore = null,
            SessionView? reconnectOf = null)
        {
            if (info.IsTelnet)
            {
                await OpenTelnetTabAsync(info);
                return;
            }
            if (launchOwned) LaunchExitCode = LaunchExit.Connection;
            // 세션 개수 제한 (Multi 그리드 4×4와 맞춤)
            if (OpenTabs.Count >= MaxSessions)
            {
                var limitDialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("세션 개수 제한", "Session limit"),
                    Content = Helpers.Loc.T(
                        $"세션은 최대 {MaxSessions}개까지 열 수 있습니다. 탭을 닫고 다시 시도하세요.",
                        $"You can open up to {MaxSessions} sessions. Close a tab and try again."),
                    CloseButtonText = Helpers.Loc.T("확인", "OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await ShowConnectionDialogAsync(limitDialog);
                info.ClearTransientSecrets();
                return;
            }

            try
            {
                SshConnectionPreflightValidator.Validate(info);
            }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                await HandlePreflightFailureAsync(info, error);
                info.ClearTransientSecrets();
                return;
            }

            if (!await ConfirmHighRiskConnectionFeaturesAsync(info))
            {
                if (launchOwned) LaunchExitCode = LaunchExit.Cancelled;
                info.ClearTransientSecrets();
                return;
            }

            bool? declinedHostKey = null;
            ConfigureSshPrompts(info, launchOwned, hostKey => declinedHostKey = hostKey);

            ISshSession session;
            try
            {
                session = _sessions.Create(info);
            }
            catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
            {
                await HandlePreflightFailureAsync(info, error);
                info.ClearTransientSecrets();
                return;
            }
            sutty.Command.HostProfile? savedProfile = null;
            var startup = launchOwned && info.Mode != SessionMode.SftpOnly ? new InteractiveLaunch() : null;
            var launchRun = launchOwned ? _openingRun : null;
            if (startup != null && launchRun != null) launchRun.Interactive = startup;
            var tab = MountSessionTab(session, startup, launchOwned, restore);

            var timer = Stopwatch.StartNew();
            var outcome = ConnectionAttemptOutcome.Failed;
            using var attempt = new ConnectAttempt(this, session);
            string? errorCode = ConnectionDiagnosticErrorCodes.UnexpectedFailure;
            try
            {
                InteractiveLaunchResult? launchResult = null;
                if (startup != null)
                {
                    launchResult = await ConnectInteractiveAsync(session, startup);
                    LaunchExitCode = LaunchResultCode(launchResult.Value);
                }
                else if (launchOwned)
                {
                    using var connect = new CancellationTokenSource();
                    if (launchRun != null) launchRun.Connect = connect;
                    try
                    {
                        await session.ConnectAsync(connect.Token);
                        if (session.State == SessionState.Connected && session.SftpState == SftpConnectionState.Ready)
                            LaunchExitCode = LaunchExit.Success;
                        else if (LaunchExitCode == LaunchExit.Cancelled)
                            launchResult = InteractiveLaunchResult.Cancelled;
                    }
                    finally { if (launchRun != null) launchRun.Connect = null; }
                }
                else await session.ConnectAsync(attempt.Token);

                if (launchResult == InteractiveLaunchResult.TerminalFailed)
                {
                    errorCode = ConnectionDiagnosticErrorCodes.PtyRequestFailed;
                }
                else if (launchResult == InteractiveLaunchResult.Cancelled)
                {
                    outcome = ConnectionAttemptOutcome.Cancelled;
                    errorCode = ConnectionDiagnosticErrorCodes.ConnectionCancelled;
                }
                else if (launchResult == InteractiveLaunchResult.Ready ||
                         (startup == null && session.State == SessionState.Connected))
                {
                    outcome = ConnectionAttemptOutcome.Success;
                    errorCode = null;
                    // A tab that never got a shell shows nothing worth keeping once its server is reached.
                    // One that had a shell stays with its output.
                    if (reconnectOf is { HadShell: false } &&
                        OpenTabs.FirstOrDefault(open => ReferenceEquals(open.DataContext, reconnectOf)) is { } failedTab)
                        await CloseShellTabAsync(failedTab, automatic: false);
                    // Persist only after the connection proves usable. This keeps failed
                    // one-off attempts out of Saved Hosts while secrets are still available
                    // for an explicitly requested encrypted-vault save.
                    if (_panes.Contains(tab) && info.RequiredHostKey == null && ConnectionPersistencePolicy.ShouldOfferSave(
                            outcome,
                            info.SaveProfile,
                            info.SavedHostId, launchOwned))
                    {
                        await OfferSaveAfterSuccessAsync(info, attempt.Token);
                        (tab.DataContext as SessionView)?.RefreshTabIdentity?.Invoke();
                    }
                    if (ConnectionPersistencePolicy.ShouldPersistProfile(
                            outcome,
                            info.SaveProfile))
                    {
                        savedProfile = await PersistSavedProfileAsync(info);
                    }
                    _homeDashboard?.RememberConnected(info);
                    var connectedProfileId = savedProfile?.Id ?? info.SavedHostId;
                    if (!string.IsNullOrWhiteSpace(connectedProfileId))
                        sutty.Command.HostProfileStore.MarkConnected(connectedProfileId);
                }
                else if (session.LastDiagnostic is { } failure)
                {
                    errorCode = failure.ErrorCode;
                }
            }
            catch (OperationCanceledException)
            {
                outcome = ConnectionAttemptOutcome.Cancelled;
                errorCode = session.LastDiagnostic?.ErrorCode ??
                    ConnectionDiagnosticErrorCodes.ConnectionCancelled;
            }
            catch (Exception error)
            {
                errorCode = session.LastDiagnostic?.ErrorCode ??
                    ConnectionExceptionClassifier.Classify(
                        error,
                        routeType: session.CorrelationContext.RouteType).ErrorCode;
                Debug.WriteLine($"Unexpected connection failure: {error.GetType().Name}");
                ConnectionLogStore.Append(
                    session.Id,
                    info.Title,
                    $"{info.Host}:{info.Port}",
                    ConnectionLogSeverity.Error,
                    "UI connection flow",
                    "SSH 연결 처리 중 예상하지 못한 오류가 발생했습니다.",
                    "An unexpected error occurred in the SSH connection flow.",
                    error.ToString());
            }
            finally
            {
                // A declined prompt can surface as an SSH handshake error. Only an explicit
                // user choice overrides transport failure, never a verification error alone.
                if (declinedHostKey.HasValue && outcome != ConnectionAttemptOutcome.Success)
                {
                    outcome = ConnectionAttemptOutcome.Cancelled;
                    errorCode = ConnectionDiagnosticErrorCodes.ConnectionCancelled;
                }
                timer.Stop();
                info.ClearTransientSecrets();
                try
                {
                    sutty.Command.HostHistoryStore.Append(
                        info.Title,
                        info.Host,
                        info.Username,
                        info.Port,
                        info.AuthMethod.ToString(),
                        info.AuthMethod == SshAuthMethod.PublicKey ? info.PrivateKeyPath : "",
                        info.Tags,
                        outcome.ToString(),
                        errorCode,
                        timer.ElapsedMilliseconds,
                        info.SavedHostId,
                        info.Route.Type.ToString());
                }
                catch (Exception historyError) when (historyError is System.IO.IOException or
                                                     Microsoft.Data.Sqlite.SqliteException or
                                                     UnauthorizedAccessException)
                {
                    Debug.WriteLine($"Connection history append failed: {historyError.GetType().Name}");
                }

                foreach (var historyPanel in _hostPanels)
                    historyPanel.RefreshFromStore();
            }

            if (outcome is ConnectionAttemptOutcome.Failed or
                ConnectionAttemptOutcome.Cancelled)
                RememberFailedSupportContext(session, errorCode);

            if (launchOwned && outcome != ConnectionAttemptOutcome.Success)
            {
                if (outcome == ConnectionAttemptOutcome.Cancelled) LaunchExitCode = LaunchExit.Cancelled;
                await CloseShellTabAsync(tab, automatic: false);
            }
            else if (outcome != ConnectionAttemptOutcome.Success && !_windowClosing && _panes.Contains(tab)
                     && tab.DataContext is SessionView { HadShell: false } view)
            {
                view.ShowConnectionIssue(outcome == ConnectionAttemptOutcome.Cancelled, declinedHostKey == true);
                view.EditConnectionRequested += async () => await EditFailedConnectionAsync(view);
                view.CloseRequested += async () => await CloseShellTabAsync(tab, automatic: false);
                view.OpenDiagnostics += async () => await ShowDiagnosticDetailsAsync(session);
                view.SafeSummary = () => BuildSafeConnectionSummary(session);
            }
        }

        private TabViewItem MountSessionTab(ISshSession session, InteractiveLaunch? startup, bool launchOwned = false,
            WorkspaceRestore<TabViewItem>? restore = null)
        {
            var info = session.Info;
            var view = new SessionView(session) { LaunchStartup = startup };
            view.OpenAssistant = OpenAssistant;
            view.AppShortcutRequested += TerminalView_AppShortcutRequested;
            view.ReconnectRequested += async (_, _) => await ReconnectSessionAsync(view);
            var workspace = new SessionWorkspaceView(
                view,
                WinRT.Interop.WindowNative.GetWindowHandle(this));
            _sessionWorkspaces[view] = workspace;
            workspace.SectionChanged += SessionWorkspace_SectionChanged;
            workspace.TerminalActivationRequested += SessionWorkspace_TerminalActivationRequested;

            // 리디자인 탭 헤더: [상태점] 세션이름 username
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = Helpers.ThemeResources.Brush(Root, "StatusIdle"),
            };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(dot);
            // Name and address. The user, route and protocol are in the tab's own header.
            var title = new TextBlock
            {
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 240,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            header.Children.Add(title);

            void UpdateStatusDot(SessionState state) =>
                dot.Fill = Helpers.ThemeResources.Brush(Root, state switch
                {
                    SessionState.Connected => "StatusGreen",
                    SessionState.Connecting or SessionState.Disconnecting => "StatusAmber",
                    SessionState.Failed => "StatusRed",
                    _ => "StatusIdle",
                });

            // 상태와 테마가 바뀔 때 코드로 만든 탭 표시도 함께 갱신한다.
            dot.ActualThemeChanged += (_, _) => UpdateStatusDot(view.ShownState);
            session.TerminalStateChanged += (_, _) =>
                DispatcherQueue.TryEnqueue(() => UpdateStatusDot(view.ShownState));
            session.StateChanged += (_, state) =>
                DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateStatusDot(view.ShownState);
                    if (state == SessionState.Failed)
                        RememberFailedSupportContext(session);
                });
            session.SftpStateChanged += (_, state) =>
            {
                if (state == SftpConnectionState.Unavailable)
                {
                    DispatcherQueue.TryEnqueue(() =>
                        RememberFailedSupportContext(session));
                }
            };

            var tab = new TabViewItem
            {
                Header = header,
                Content = NewTabDragIdentity(),
                IsClosable = true,
                DataContext = view,
                Margin = SessionTabSpacing,
            };
            tab.Tapped += SessionTab_Tapped;
            if (info.Mode == SessionMode.Integrated && session is IPortForwardingSession)
            {
                var tunnels = new MenuFlyoutItem();
                tunnels.Click += (_, _) =>
                {
                    if (!_panes.Contains(tab)) return;
                    SelectTab(tab);
                    ActivateWorkspace(workspace, SessionWorkspaceSection.Tunnels);
                };
                var menu = new MenuFlyout { Items = { tunnels } };
                menu.Opening += (_, _) => tunnels.Text = workspace.TunnelMenuText;
                tab.ContextFlyout = menu;
            }
            view.RefreshTabIdentity = FollowRemoteHost(tab, title, view.ChatTerminal,
                Helpers.SshRouteDisplay.FormatEndpoint(info.Host, info.Port),
                () => Helpers.TerminalPathText.CustomName(info.DisplayName, info.Username, info.Host));

            if (launchOwned) AdoptLaunchTab(tab);
            AddTab(tab, view.ChatTerminal, restore);
            view.ChatTerminal.PasteRequested += Terminal_PasteRequested;
            TrackShellTabLifetime(tab);
            SyncPanes();
            if (ReferenceEquals(SelectedTab, tab)) SwitchSelectedSession();
            UpdateSessionArea();
            ApplyStartupRightPanelState();
            QueueWorkspaceSnapshot();
            return tab;
        }

        private async Task ReconnectSessionAsync(SessionView sourceView)
        {
            var source = sourceView.Session;
            var disposition = ReconnectPolicy.GetDisposition(sourceView.ShownState, source.Info);
            if (disposition == ReconnectDisposition.Unavailable || _windowClosing)
                return;

            sourceView.SetReconnectPending(true);
            try
            {
                if (disposition == ReconnectDisposition.OpenSavedHost &&
                    !string.IsNullOrWhiteSpace(source.Info.SavedHostId))
                {
                    var confirm = new ContentDialog
                    {
                        XamlRoot = Content.XamlRoot,
                        Title = Helpers.Loc.T("새 SSH 셸 열기", "Open a new SSH shell"),
                        Content = source.Info.Username + "@" + source.Info.Host + ":" + source.Info.Port + "\n" +
                            Helpers.Loc.T("명령과 입력을 재생하지 않습니다. 전송은 파일에서 재개하고 터널은 직접 시작하세요.",
                                "Commands and input will not replay. Resume transfers in Files and start tunnels manually."),
                        PrimaryButtonText = Helpers.Loc.T("재연결", "Reconnect"),
                        CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                        DefaultButton = ContentDialogButton.Close,
                    };
                    if (await ShowConnectionDialogAsync(confirm, stillWanted: () => CanReconnect(sourceView)) != ContentDialogResult.Primary ||
                        !CanReconnect(sourceView)) return;
                    try
                    {
                        if (sutty.Command.HostProfileStore.GetById(source.Info.SavedHostId) is
                            { } profile)
                        {
                            // OpenHistoryDraftAsync reloads the encrypted-vault credential and
                            // creates a fresh session. It never reuses this session's terminal,
                            // command cells, trust-once decision, or transport objects.
                            await OpenHistoryDraftAsync(
                                CreateHostInfo(profile),
                                reconnect: sourceView);
                            return;
                        }
                    }
                    catch (Exception error) when (error is IOException or
                                                  UnauthorizedAccessException or
                                                  Microsoft.Data.Sqlite.SqliteException or
                                                  ArgumentException)
                    {
                        Debug.WriteLine($"Saved Host reconnect lookup failed: {error.GetType().Name}");
                    }
                }

                var draft = ReconnectPolicy.CreateCredentialFreeDraft(source.Info);
                // The profile may have been deleted after the original session opened. Do not
                // keep stale persistence or vault references in the one-off editor fallback.
                draft.SavedHostId = null;
                draft.CredentialId = null;
                draft.PortForwardings.Clear();
                draft.TerminalEncoding = sourceView.EncodingName;

                var dialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("새 SSH 세션 준비", "Prepare a new SSH session"),
                    Content = Helpers.Loc.T(
                        "재연결은 새 원격 Shell을 엽니다. 이전 명령과 터미널 입력은 자동으로 다시 실행하지 않습니다. " +
                        "보안을 위해 비밀번호와 Passphrase를 다시 확인한 뒤 연결하세요.",
                        "Reconnect opens a new remote shell. Previous commands and terminal input are not replayed. " +
                        "For safety, review the password or passphrase before connecting."),
                    PrimaryButtonText = Helpers.Loc.T("연결 정보 확인", "Review connection"),
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };
                if (await ShowConnectionDialogAsync(dialog, stillWanted: () => CanReconnect(sourceView)) != ContentDialogResult.Primary ||
                    !CanReconnect(sourceView))
                    return;

                SelectNavigationItem("Home");
                _homeDashboard?.ApplyConnectionDraft(draft);
                DispatcherQueue.TryEnqueue(FocusQuickConnect);
            }
            finally
            {
                if (!_windowClosing)
                    sourceView.SetReconnectPending(false);
            }
        }

        private async Task HandlePreflightFailureAsync(
            SshConnectionInfo info,
            Exception error)
        {
            var routeType = info.Route is { Type: var requestedRoute } &&
                            Enum.IsDefined(requestedRoute)
                ? requestedRoute
                : ConnectionRouteType.Direct;
            var authenticationType = Enum.IsDefined(info.AuthMethod)
                ? info.AuthMethod
                : SshAuthMethod.Password;
            var diagnosis = ConnectionExceptionClassifier.Classify(
                error,
                error is RoutePolicyViolationException
                    ? ConnectionDiagnosticStage.ProxyOrJumpRoute
                    : null,
                routeType);
            var correlationId = Guid.NewGuid().ToString("N");
            ConnectionDiagnosticEventStore.Shared.Append(correlationId, diagnosis);
            RememberFailedSupportContext(
                routeType,
                authenticationType,
                diagnosis.ErrorCode,
                diagnosis.Stage,
                correlationId,
                allowUnsequencedOverwrite: true);

            ConnectionLogStore.Append(
                Guid.ParseExact(correlationId, "N"),
                info.Title,
                $"{info.Host}:{info.Port}",
                ConnectionLogSeverity.Error,
                "Connection Doctor",
                "네트워크 연결 전에 설정 검증이 실패했습니다.",
                "Connection settings failed validation before network access.",
                diagnosis.TechnicalDetail);

            await ShowPreflightFailureAsync(
                diagnosis,
                routeType,
                authenticationType,
                correlationId);
        }

        private async Task ShowPreflightFailureAsync(
            ConnectionDiagnosticResult diagnosis,
            ConnectionRouteType routeType,
            SshAuthMethod authenticationType,
            string correlationId)
        {
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(
                    "네트워크에 연결하기 전에 설정을 확인해야 합니다.",
                    "Review the settings before a network connection can start."),
                Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });

            var identity = new StackPanel { Spacing = 3 };
            identity.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(diagnosis.UserActionKo, diagnosis.UserActionEn),
                Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(identity);
            content.Children.Add(new Expander
            {
                Header = Helpers.Loc.T("진단 상세", "Diagnostic details"),
                Content = CreateDiagnosticDetails(correlationId, diagnosis),
            });
            content.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(
                    "복사 요약과 지원 번들은 Hostname·사용자 이름·비밀번호·경로를 포함하지 않습니다.",
                    "The copied summary and support bundle exclude hostnames, usernames, passwords, and paths."),
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
            });

            var dialog = new ContentDialog
            {
                Title = Helpers.Loc.T("연결 설정 확인", "Connection Doctor"),
                Content = new ScrollViewer
                {
                    MaxHeight = 580,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = content,
                },
                PrimaryButtonText = Helpers.Loc.T("상세 로그 열기", "Open detailed logs"),
                SecondaryButtonText = Helpers.Loc.T("안전한 요약 복사", "Copy safe summary"),
                CloseButtonText = Helpers.Loc.T("닫기", "Close"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
            };

            var result = await ShowConnectionDialogAsync(dialog);
            if (result == ContentDialogResult.Primary)
                OpenTroubleshooting();
            else if (result == ContentDialogResult.Secondary)
            {
                Helpers.ClipboardHelper.CopyText(BuildSafeDiagnosticSummary(
                    diagnosis,
                    routeType,
                    authenticationType,
                    correlationId));
            }
        }

        private async Task EditFailedConnectionAsync(SessionView view)
        {
            if (!CanReconnect(view)) return;
            var source = view.Session.Info;
            if (!string.IsNullOrWhiteSpace(source.SavedHostId))
            {
                try
                {
                    if (sutty.Command.HostProfileStore.GetById(source.SavedHostId) is { IsExternalCommand: false } host)
                    {
                        await EditSavedHostAsync(CreateHostInfo(host));
                        return;
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                              Microsoft.Data.Sqlite.SqliteException or ArgumentException)
                {
                    Debug.WriteLine($"Could not reload host for editing: {error.GetType().Name}");
                }
            }

            var draft = ReconnectPolicy.CreateCredentialFreeDraft(source);
            draft.SavedHostId = null;
            draft.CredentialId = null;
            draft.TerminalEncoding = view.EncodingName;
            SelectNavigationItem("Home");
            _homeDashboard?.ApplyConnectionDraft(draft);
            DispatcherQueue.TryEnqueue(FocusQuickConnect);
        }

        private async Task ShowDiagnosticDetailsAsync(ISshSession session)
        {
            var result = await ShowConnectionDialogAsync(new ContentDialog
            {
                Title = Helpers.Loc.T("연결 진단 상세", "Connection diagnostics"),
                Content = new ScrollViewer
                {
                    MaxHeight = 460,
                    Content = CreateDiagnosticDetails(session.CorrelationContext.CorrelationId, session.LastDiagnostic),
                },
                PrimaryButtonText = Helpers.Loc.T("상세 로그 열기", "Open detailed logs"),
                CloseButtonText = Helpers.Loc.T("닫기", "Close"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
            });
            if (result == ContentDialogResult.Primary) OpenTroubleshooting();
        }

        private StackPanel CreateDiagnosticDetails(
            string correlationId,
            ConnectionDiagnosticResult? diagnosis)
        {
            var details = new StackPanel { Spacing = 8 };
            details.Children.Add(CreateConnectionStageSummary(correlationId));
            if (diagnosis is not null)
            {
                details.Children.Add(new TextBlock
                {
                    Text = $"{diagnosis.ErrorCode} · " +
                        $"{LocalizeDiagnosticStage(diagnosis.Stage)}",
                    Foreground = Helpers.ThemeResources.Brush(Root, "StatusRed"),
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 10.5,
                    IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            details.Children.Add(new TextBlock
            {
                Text = string.Join(
                    Environment.NewLine,
                    new[]
                    {
                        diagnosis?.TechnicalDetail,
                        $"correlation={correlationId}",
                    }.Where(value => !string.IsNullOrWhiteSpace(value))),
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 10.5,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
            });
            return details;
        }

        private Border CreateConnectionStageSummary(string correlationId)
        {
            var latestByStage = ConnectionDiagnosticEventStore.Shared
                .Snapshot(correlationId, 128)
                .GroupBy(entry => entry.Stage)
                .ToDictionary(group => group.Key, group => group.Last());
            var stages = new StackPanel { Spacing = 5 };
            stages.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T("연결 단계", "Connection stages"),
                CharacterSpacing = 55,
                FontSize = 10.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
            });

            foreach (var stage in Enum.GetValues<ConnectionDiagnosticStage>())
            {
                latestByStage.TryGetValue(stage, out var entry);
                var status = entry?.Status ?? ConnectionDiagnosticStatus.NotStarted;
                var colorKey = status switch
                {
                    ConnectionDiagnosticStatus.Succeeded => "StatusGreen",
                    ConnectionDiagnosticStatus.Failed => "StatusRed",
                    ConnectionDiagnosticStatus.Cancelled => "StatusAmber",
                    ConnectionDiagnosticStatus.Running => "AccentTeal",
                    _ => "TextFaint",
                };
                var statusText = LocalizeDiagnosticStatus(status);
                var detail = entry is { ErrorCode: not ConnectionDiagnosticErrorCodes.None }
                    ? $"{statusText} · {entry.ErrorCode}"
                    : statusText;
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock
                {
                    Text = status switch
                    {
                        ConnectionDiagnosticStatus.Succeeded => "✓",
                        ConnectionDiagnosticStatus.Failed => "×",
                        ConnectionDiagnosticStatus.Cancelled => "!",
                        ConnectionDiagnosticStatus.Running => "…",
                        ConnectionDiagnosticStatus.Skipped => "—",
                        _ => "○",
                    },
                    Width = 14,
                    Foreground = Helpers.ThemeResources.Brush(Root, colorKey),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center,
                });
                var stageText = new TextBlock
                {
                    Text = LocalizeDiagnosticStage(stage),
                    FontSize = 10.5,
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(stageText, 1);
                row.Children.Add(stageText);
                var detailText = new TextBlock
                {
                    Text = detail,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 9.5,
                    Foreground = Helpers.ThemeResources.Brush(Root, colorKey),
                };
                Grid.SetColumn(detailText, 2);
                row.Children.Add(detailText);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                    row,
                    $"{LocalizeDiagnosticStage(stage)}, {detail}");
                stages.Children.Add(row);
            }

            return new Border
            {
                Padding = new Thickness(10),
                Background = Helpers.ThemeResources.Brush(Root, "CardBg"),
                BorderBrush = Helpers.ThemeResources.Brush(Root, "CardBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Child = stages,
            };
        }

        internal static string LocalizeDiagnosticStage(ConnectionDiagnosticStage stage) => stage switch
        {
            ConnectionDiagnosticStage.InputValidation => Helpers.Loc.T("입력값 검증", "Input validation"),
            ConnectionDiagnosticStage.DnsAndTcp => Helpers.Loc.T("DNS·TCP", "DNS and TCP"),
            ConnectionDiagnosticStage.ProxyOrJumpRoute => Helpers.Loc.T("프록시·점프 호스트 경로", "Proxy or jump route"),
            ConnectionDiagnosticStage.SshHandshake => Helpers.Loc.T("SSH 핸드셰이크", "SSH handshake"),
            ConnectionDiagnosticStage.HostKey => Helpers.Loc.T("호스트 키", "Host key"),
            ConnectionDiagnosticStage.Authentication => Helpers.Loc.T("인증", "Authentication"),
            ConnectionDiagnosticStage.Pty => "PTY",
            ConnectionDiagnosticStage.SftpSubsystem => Helpers.Loc.T("SFTP 하위 시스템", "SFTP subsystem"),
            ConnectionDiagnosticStage.PortForwarding => Helpers.Loc.T("포트 포워딩", "Port forwarding"),
            _ => stage.ToString(),
        };

        private static string LocalizeDiagnosticStatus(ConnectionDiagnosticStatus status) => status switch
        {
            ConnectionDiagnosticStatus.NotStarted => Helpers.Loc.T("미실행", "Not run"),
            ConnectionDiagnosticStatus.Running => Helpers.Loc.T("진행 중", "Running"),
            ConnectionDiagnosticStatus.Succeeded => Helpers.Loc.T("성공", "Succeeded"),
            ConnectionDiagnosticStatus.Failed => Helpers.Loc.T("실패", "Failed"),
            ConnectionDiagnosticStatus.Cancelled => Helpers.Loc.T("취소", "Cancelled"),
            ConnectionDiagnosticStatus.Skipped => Helpers.Loc.T("건너뜀", "Skipped"),
            _ => status.ToString(),
        };

        private static string BuildSafeConnectionSummary(ISshSession session) =>
            BuildSafeDiagnosticSummary(
                session.LastDiagnostic,
                session.CorrelationContext.RouteType,
                session.Info.AuthMethod,
                session.CorrelationContext.CorrelationId);

        private static string BuildSafeDiagnosticSummary(
            ConnectionDiagnosticResult? diagnosis,
            ConnectionRouteType routeType,
            SshAuthMethod authenticationType,
            string correlationId)
        {
            var action = diagnosis is null
                ? Helpers.Loc.T("연결 설정을 확인한 뒤 다시 시도하세요.", "Review the connection settings and retry.")
                : Helpers.Loc.T(diagnosis.UserActionKo, diagnosis.UserActionEn);
            return string.Join(
                Environment.NewLine,
                Helpers.AppReleaseInfo.DisplayVersion,
                $"Code: {diagnosis?.ErrorCode ?? ConnectionDiagnosticErrorCodes.UnexpectedFailure}",
                $"Stage: {(diagnosis is null ? "Unknown" : diagnosis.Stage)}",
                $"Route: {routeType}",
                $"Authentication: {authenticationType}",
                $"Correlation ID: {correlationId}",
                $"Action: {action}",
                $"Technical: {diagnosis?.TechnicalDetail ?? "Unavailable"}");
        }

        private void SelectNavigationItem(string tag)
        {
            var item = LeftNav.MenuItems
                .Concat(LeftNav.FooterMenuItems)
                .OfType<NavigationViewItem>()
                .FirstOrDefault(candidate => string.Equals(candidate.Tag as string, tag, StringComparison.Ordinal));
            if (item is null)
                return;
            if (ReferenceEquals(LeftNav.SelectedItem, item) &&
                Enum.TryParse<AppGlobalPage>(tag, out var page))
            {
                // Removing and re-adding the page on screen can deliver its Unloaded late, which
                // empties the file browser. Refresh it in place instead.
                if (_navigation.IsGlobalPageOpen(page) &&
                    (_shellState.IsDetailsPaneOpen || _shellState.IsFullPageVisible))
                {
                    GetGlobalPage(page);
                    UpdateSessionArea();
                    return;
                }
                NavigateGlobal(page);
            }
            else
            {
                LeftNav.SelectedItem = item;
            }
        }

        private async Task<sutty.Command.HostProfile?> PersistSavedProfileAsync(SshConnectionInfo info, bool editing = false)
        {
            if (info.IsOneTimeBastion || !info.SaveProfile) return null;

            var originalCredentialId = info.CredentialId;
            // An edited host can name another target now. Its old credential is not used there, only removed.
            var supersededCredentialId = originalCredentialId;
            string? credentialId = null;
            string? createdCredentialId = null;

            try
            {
                if (info.RememberCredential)
                {
                    var secret = new CredentialSecret(
                        Password: info.AuthMethod is SshAuthMethod.Password or
                            SshAuthMethod.KeyboardInteractive ? info.Password : "",
                        PrivateKeyPassphrase: info.AuthMethod == SshAuthMethod.PublicKey
                            ? info.Passphrase
                            : "",
                        RoutePassword: info.Route.Type is not ConnectionRouteType.Direct and
                            not ConnectionRouteType.ExternalProxyCommand
                            ? info.Route.Password
                            : "",
                        RoutePrivateKeyPassphrase: info.Route.Type == ConnectionRouteType.SshJump &&
                                                   info.Route.AuthMethod == SshAuthMethod.PublicKey
                            ? info.Route.Passphrase
                            : "");

                    if (secret.IsEmpty)
                    {
                        // A hidden form or a server prompt may leave the secret fields empty.
                        // The form drops the old credential ID when the sign-in changes.
                        credentialId = editing || info.AuthMethod is SshAuthMethod.Password or SshAuthMethod.KeyboardInteractive
                            ? originalCredentialId : null;
                    }
                    else
                    {
                        // Write a new encrypted record first. The profile reference is then
                        // swapped atomically in SQLite, so a failed save never corrupts the
                        // credential used by the existing profile.
                        credentialId = LocalCredentialVault.Default.Store(secret);
                        createdCredentialId = credentialId;
                    }
                }

                if (supersededCredentialId is null && !string.IsNullOrWhiteSpace(info.SavedHostId))
                    supersededCredentialId = sutty.Command.HostProfileStore.GetById(info.SavedHostId)?.CredentialId;
                var profile = sutty.Command.HostProfileStore.Save(new sutty.Command.HostProfileDraft
                {
                    LaunchKind = info.IsTelnet ? sutty.Command.HostProfileStore.TelnetKind : "SuttySsh",
                    DisplayName = info.Title,
                    Host = info.Host,
                    Port = info.Port,
                    Username = info.Username,
                    AuthMethod = info.AuthMethod.ToString(),
                    PrivateKeyPath = info.AuthMethod == SshAuthMethod.PublicKey ? info.PrivateKeyPath : "",
                    Tags = info.Tags,
                    GroupName = info.GroupName,
                    Environment = info.Environment,
                    IsFavorite = info.IsFavorite,
                    CredentialId = credentialId,
                    Route = PersistRoute(info),
                    Tunnels = info.PortForwardings.Select(PersistTunnel).ToArray(),
                }, info.SavedHostId);

                info.SavedHostId = profile.Id;
                info.CredentialId = profile.CredentialId;

                if (!string.IsNullOrWhiteSpace(supersededCredentialId) &&
                    !string.Equals(supersededCredentialId, credentialId, StringComparison.Ordinal))
                {
                    try { LocalCredentialVault.Default.Delete(supersededCredentialId); }
                    catch (Exception cleanupError) when (cleanupError is System.IO.IOException or
                                                         UnauthorizedAccessException or
                                                         System.Security.Cryptography.CryptographicException or
                                                         System.ComponentModel.Win32Exception or
                                                         ArgumentException)
                    {
                        Debug.WriteLine(
                            $"Superseded encrypted credential cleanup failed: {cleanupError.GetType().Name}");
                    }
                }
                return profile;
            }
            catch (Exception error) when (error is System.IO.IOException or
                                          UnauthorizedAccessException or
                                          System.Security.Cryptography.CryptographicException or
                                          System.ComponentModel.Win32Exception or
                                          Microsoft.Data.Sqlite.SqliteException or
                                          ArgumentException or InvalidOperationException)
            {
                if (!string.IsNullOrWhiteSpace(createdCredentialId))
                {
                    try { LocalCredentialVault.Default.Delete(createdCredentialId); }
                    catch (Exception cleanupError) when (cleanupError is System.IO.IOException or
                                                         UnauthorizedAccessException or
                                                         System.Security.Cryptography.CryptographicException or
                                                         System.ComponentModel.Win32Exception or
                                                         ArgumentException)
                    {
                        Debug.WriteLine(
                            $"Failed credential rollback cleanup: {cleanupError.GetType().Name}");
                    }
                }

                Debug.WriteLine($"Saved-host persistence failed: {error.GetType().Name}");
                var warning = new ContentDialog
                {
                    Title = Helpers.Loc.T("호스트 저장 실패", "Could not save host"),
                    Content = editing
                        ? Helpers.Loc.T("호스트 또는 자격 증명을 저장하지 못했습니다. 입력 내용을 확인하고 다시 시도하세요.",
                            "Could not save the host or credential. Review the form and try again.")
                        : Helpers.Loc.T(
                        "저장 호스트 또는 자격증명을 기록하지 못했습니다. 이번 연결은 계속 진행합니다.",
                        "The saved host or credential could not be written. This connection attempt will continue."),
                    CloseButtonText = Helpers.Loc.T("확인", "OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await ShowConnectionDialogAsync(warning);
                return null;
            }
        }

        private async Task<bool> ConfirmHighRiskConnectionFeaturesAsync(SshConnectionInfo info)
        {
            if (info.Route?.Type == ConnectionRouteType.ExternalProxyCommand)
            {
                string expandedCommand;
                try
                {
                    expandedCommand = ProxyCommandTemplate.Expand(
                        info.Route.Command,
                        info.Host,
                        info.Port,
                        info.Username);
                }
                catch (RoutePolicyViolationException error)
                {
                    var invalidDialog = new ContentDialog
                    {
                        Title = Helpers.Loc.T(
                            "ProxyCommand 안전성 검사 실패",
                            "ProxyCommand safety check failed"),
                        Content = error.Message,
                        CloseButtonText = Helpers.Loc.T("확인", "OK"),
                        XamlRoot = Content.XamlRoot,
                    };
                    await ShowConnectionDialogAsync(invalidDialog);
                    return false;
                }

                var commandWarning = new TextBlock
                {
                    Text = Helpers.Loc.T(
                        "ProxyCommand는 이 컴퓨터에서 임의 명령을 실행할 수 있습니다. 아래 최종 명령을 확인한 뒤 계속하세요.",
                        "ProxyCommand can run an arbitrary local command. Review the final command before continuing."),
                    Foreground = Helpers.ThemeResources.Brush(Root, "StatusRed"),
                    TextWrapping = TextWrapping.Wrap,
                };
                var commandPreview = new TextBox
                {
                    Text = expandedCommand,
                    IsReadOnly = true,
                    AcceptsReturn = false,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    TextWrapping = TextWrapping.Wrap,
                };
                var commandContent = new StackPanel { Spacing = 12 };
                commandContent.Children.Add(commandWarning);
                commandContent.Children.Add(commandPreview);
                var commandDialog = new ContentDialog
                {
                    Title = Helpers.Loc.T(
                        "ProxyCommand 실행 확인",
                        "Confirm ProxyCommand execution"),
                    Content = commandContent,
                    PrimaryButtonText = Helpers.Loc.T("확인 후 연결", "Review and connect"),
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Content.XamlRoot,
                };
                if (await ShowConnectionDialogAsync(commandDialog) != ContentDialogResult.Primary)
                    return false;
            }

            // Stopped definitions are checked when explicitly started in Tunnels.
            if (!info.StartForwardingsOnConnect) return true;
            var externalBindings = (info.PortForwardings ?? [])
                .Where(rule => ForwardingExposurePolicy.IsExternalBind(rule.BindHost))
                .Select(rule => $"{rule.Type}: {rule.BindHost}:{rule.BindPort}")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (externalBindings.Length == 0)
                return true;

            var forwardingWarning = new TextBlock
            {
                Text = Helpers.Loc.T(
                    "아래 포워딩은 루프백 전용이 아니므로 다른 장치에서 접근할 수 있습니다. 방화벽과 접근 정책을 확인한 경우에만 계속하세요.\n\n" +
                    string.Join(Environment.NewLine, externalBindings),
                    "The forwarding listeners below are not loopback-only and may be reachable from other devices. Continue only after reviewing firewall and access policy.\n\n" +
                    string.Join(Environment.NewLine, externalBindings)),
                Foreground = Helpers.ThemeResources.Brush(Root, "StatusRed"),
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                TextWrapping = TextWrapping.Wrap,
            };
            var forwardingDialog = new ContentDialog
            {
                Title = Helpers.Loc.T("외부 포트 노출 경고", "External port exposure warning"),
                Content = forwardingWarning,
                PrimaryButtonText = Helpers.Loc.T(
                    "위험을 이해하고 연결",
                    "I understand, connect"),
                CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
            };
            return await ShowConnectionDialogAsync(forwardingDialog) == ContentDialogResult.Primary;
        }

        private static sutty.Command.HostRouteProfile PersistRoute(SshConnectionInfo info) => new()
        {
            Id = info.Route.Id,
            Type = info.Route.Type.ToString(),
            Host = info.Route.Host,
            Port = info.Route.Port,
            Username = info.Route.Username,
            AuthMethod = info.Route.AuthMethod.ToString(),
            PrivateKeyPath = info.Route.PrivateKeyPath,
            Command = info.Route.Command,
            ProxyDns = info.Route.ProxyDns,
            DisableDirect = info.RoutePolicy.DisableDirect,
        };

        private static sutty.Command.HostTunnelProfile PersistTunnel(
            SshPortForwardingRule tunnel) => new()
        {
            Type = tunnel.Type.ToString(),
            BindHost = tunnel.BindHost,
            BindPort = tunnel.BindPort,
            DestinationHost = tunnel.DestinationHost,
            DestinationPort = tunnel.DestinationPort,
        };

        private Task<System.Collections.Generic.IReadOnlyList<string>?>
            PromptKeyboardInteractiveAsync(
                KeyboardInteractiveChallenge challenge,
                CancellationToken ct) => DispatchPromptToUiAsync(
                    () => ShowKeyboardInteractivePromptAsync(challenge, ct),
                    ct);

        private Task<TResult> DispatchPromptToUiAsync<TResult>(
            Func<Task<TResult>> prompt,
            CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(prompt);
            if (DispatcherQueue.HasThreadAccess)
                return prompt();

            var completion = new TaskCompletionSource<TResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(async () =>
                {
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        completion.TrySetResult(await prompt());
                    }
                    catch (Exception error)
                    {
                        completion.TrySetException(error);
                    }
                }))
            {
                completion.TrySetException(new InvalidOperationException(
                    "The SSH prompt could not be dispatched to the UI."));
            }
            return completion.Task.WaitAsync(ct);
        }

        private async Task<System.Collections.Generic.IReadOnlyList<string>?>
            ShowKeyboardInteractivePromptAsync(
                KeyboardInteractiveChallenge challenge,
                CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (challenge.Prompts.Count is < 1 or > 16)
                throw new InvalidOperationException(
                    "The server supplied an invalid number of authentication prompts.");

            await _hostKeyPromptGate.WaitAsync(ct);
            try
            {
                var content = new StackPanel { Spacing = 9, MinWidth = 340 };
                if (!string.IsNullOrWhiteSpace(challenge.Instruction))
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = challenge.Instruction,
                        Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                        TextWrapping = TextWrapping.Wrap,
                    });
                }

                var readers = new System.Collections.Generic.List<Func<string>>();
                foreach (var prompt in challenge.Prompts)
                {
                    var request = string.IsNullOrWhiteSpace(prompt.Request)
                        ? Helpers.Loc.T("응답", "Response")
                        : prompt.Request[..Math.Min(prompt.Request.Length, 512)];
                    if (prompt.IsEchoed)
                    {
                        var input = new TextBox { Header = request, MinWidth = 340 };
                        content.Children.Add(input);
                        readers.Add(() => input.Text);
                    }
                    else
                    {
                        var input = new PasswordBox { Header = request, MinWidth = 340 };
                        content.Children.Add(input);
                        readers.Add(() => input.Password);
                    }
                }

                var dialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("SSH 추가 인증", "Additional SSH authentication"),
                    Content = new ScrollViewer
                    {
                        MaxHeight = 480,
                        Content = content,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    },
                    PrimaryButtonText = Helpers.Loc.T("응답 전송", "Submit responses"),
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };
                if (await ShowConnectionDialogAsync(dialog, ct) != ContentDialogResult.Primary)
                    return null;
                ct.ThrowIfCancellationRequested();
                return readers.Select(read => read()).ToArray();
            }
            finally
            {
                _hostKeyPromptGate.Release();
            }
        }

        private async Task<HostKeyDecision> PromptUnknownHostKeyAsync(
            HostKeyVerification verification,
            CancellationToken ct)
        {
            await _hostKeyPromptGate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();

                var details = new StackPanel { Spacing = 8 };
                details.Children.Add(new TextBlock
                {
                    Text = Helpers.Loc.T(
                        "이 서버의 공개 호스트키가 아직 저장되어 있지 않습니다. 아래 지문을 서버 관리자와 확인하세요.",
                        "This server's public host key is not saved yet. Verify the fingerprint with the server administrator."),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                });
                details.Children.Add(new TextBlock
                {
                    Text = verification.Endpoint.Value,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                    IsTextSelectionEnabled = true,
                });
                details.Children.Add(new TextBlock
                {
                    Text = verification.PresentedKey.Algorithm,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                    IsTextSelectionEnabled = true,
                });
                details.Children.Add(new TextBlock
                {
                    Text = verification.PresentedKey.Sha256Fingerprint,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    Foreground = Helpers.ThemeResources.Brush(Root, "AccentTeal"),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                });

                var dialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("알 수 없는 SSH 호스트", "Unknown SSH host"),
                    Content = details,
                    PrimaryButtonText = Helpers.Loc.T("신뢰하고 저장", "Trust and save"),
                    SecondaryButtonText = Helpers.Loc.T("이번만 연결", "Connect once"),
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Content.XamlRoot,
                };

                return (await ShowConnectionDialogAsync(dialog, ct)) switch
                {
                    ContentDialogResult.Primary => HostKeyDecision.TrustAndSave,
                    ContentDialogResult.Secondary => HostKeyDecision.TrustOnce,
                    _ => HostKeyDecision.Cancel,
                };
            }
            finally
            {
                _hostKeyPromptGate.Release();
            }
        }

        private async Task<HostKeyRotationDecision> PromptChangedHostKeyRotationAsync(
            HostKeyVerification verification,
            CancellationToken ct)
        {
            await _hostKeyPromptGate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (verification.TrustedKey is null)
                    return HostKeyRotationDecision.Cancelled;

                var confirm = new CheckBox
                {
                    Content = Helpers.Loc.T(
                        "서버 관리자와 두 지문을 직접 확인했습니다.",
                        "I independently verified both fingerprints with the server administrator."),
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                };
                var reason = new TextBox
                {
                    Header = Helpers.Loc.T("변경 사유", "Reason for rotation"),
                    PlaceholderText = Helpers.Loc.T(
                        "예: 계획된 서버 키 교체",
                        "For example: planned server-key rotation"),
                    MaxLength = HostKeyRotationReason.MaximumLength,
                };
                var details = new StackPanel { Spacing = 10 };
                details.Children.Add(new TextBlock
                {
                    Text = Helpers.Loc.T(
                        "경고: 저장된 호스트 키와 서버가 제시한 키가 다릅니다. 예상한 교체인지 별도 경로로 확인하기 전에는 계속하지 마세요.",
                        "Warning: the server key differs from the saved key. Do not continue until you verify the change through an independent channel."),
                    Foreground = Helpers.ThemeResources.Brush(Root, "StatusRed"),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                });
                details.Children.Add(new TextBlock
                {
                    Text = verification.Endpoint.Value,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                    IsTextSelectionEnabled = true,
                });
                details.Children.Add(CreateHostKeyComparisonBlock(
                    Helpers.Loc.T("기존 키", "Saved key"),
                    verification.TrustedKey,
                    "TextMuted"));
                details.Children.Add(CreateHostKeyComparisonBlock(
                    Helpers.Loc.T("새 키", "Presented key"),
                    verification.PresentedKey,
                    "StatusAmber"));
                details.Children.Add(confirm);
                details.Children.Add(reason);
                details.Children.Add(new TextBlock
                {
                    Text = Helpers.Loc.T(
                        "변경 사유는 이 PC의 로컬 보안 활동 기록에 평문으로 저장됩니다. 비밀번호·OTP 등 비밀정보를 입력하지 마세요.",
                        "The reason is stored in plaintext in this PC's local security activity. Do not enter passwords, OTPs, or other secrets."),
                    FontSize = 10,
                    Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                    TextWrapping = TextWrapping.Wrap,
                });

                var dialog = new ContentDialog
                {
                    Title = Helpers.Loc.T("SSH 호스트 키 변경", "SSH host key changed"),
                    Content = new ScrollViewer
                    {
                        MaxHeight = 520,
                        Content = details,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    },
                    PrimaryButtonText = Helpers.Loc.T("확인한 키로 교체", "Rotate verified key"),
                    CloseButtonText = Helpers.Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close,
                    IsPrimaryButtonEnabled = false,
                    XamlRoot = Content.XamlRoot,
                };

                void UpdateConfirmationState()
                {
                    dialog.IsPrimaryButtonEnabled =
                        confirm.IsChecked == true &&
                        HostKeyRotationReason.TryNormalize(reason.Text, out _);
                }

                confirm.Checked += (_, _) => UpdateConfirmationState();
                confirm.Unchecked += (_, _) => UpdateConfirmationState();
                reason.TextChanged += (_, _) => UpdateConfirmationState();
                if (await ShowConnectionDialogAsync(dialog, ct) != ContentDialogResult.Primary)
                    return HostKeyRotationDecision.Cancelled;

                ct.ThrowIfCancellationRequested();
                if (!HostKeyRotationReason.TryNormalize(reason.Text, out var normalizedReason))
                    return HostKeyRotationDecision.Cancelled;
                return new HostKeyRotationDecision(true, normalizedReason);
            }
            finally
            {
                _hostKeyPromptGate.Release();
            }
        }

        private Border CreateHostKeyComparisonBlock(
            string label,
            HostKeyData key,
            string fingerprintBrush)
        {
            var content = new StackPanel { Spacing = 3 };
            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
            });
            content.Children.Add(new TextBlock
            {
                Text = key.Algorithm,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                Foreground = Helpers.ThemeResources.Brush(Root, "TextPrimary"),
                IsTextSelectionEnabled = true,
            });
            content.Children.Add(new TextBlock
            {
                Text = key.Sha256Fingerprint,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                Foreground = Helpers.ThemeResources.Brush(Root, fingerprintBrush),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });

            return new Border
            {
                Padding = new Thickness(10),
                Background = Helpers.ThemeResources.Brush(Root, "CardBg"),
                BorderBrush = Helpers.ThemeResources.Brush(Root, "CardBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Child = content,
            };
        }

        private async Task OfferSaveAfterSuccessAsync(SshConnectionInfo info, CancellationToken ct)
        {
            if (info.IsOneTimeBastion || info.SaveProfile || !string.IsNullOrWhiteSpace(info.SavedHostId))
                return;

            var nameBox = new TextBox
            {
                Header = Helpers.Loc.T("표시 이름", "Display name"),
                Text = info.Title,
                PlaceholderText = info.Host,
            };
            var rememberSecret = new CheckBox
            {
                Content = Helpers.Loc.T(
                    "자격증명을 Windows 암호화 저장소에 저장",
                    "Save credential in the Windows encrypted vault"),
                IsChecked = false,
                Visibility = info.AuthMethod is SshAuthMethod.Password or
                    SshAuthMethod.KeyboardInteractive or SshAuthMethod.PublicKey
                    ? Visibility.Visible
                    : Visibility.Collapsed,
            };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new TextBlock
            {
                Text = Helpers.Loc.T(
                    "연결에 성공했습니다. 다음 연결을 위해 이 호스트를 저장할 수 있습니다.",
                    "Connection succeeded. You can save this host for next time."),
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(nameBox);
            content.Children.Add(rememberSecret);

            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = Helpers.Loc.T("호스트 저장", "Save host"),
                Content = content,
                PrimaryButtonText = Helpers.Loc.T("저장", "Save"),
                CloseButtonText = Helpers.Loc.T("지금은 안 함", "Not now"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await ShowConnectionDialogAsync(dialog, ct) != ContentDialogResult.Primary)
                return;

            info.DisplayName = string.IsNullOrWhiteSpace(nameBox.Text)
                ? info.Title
                : nameBox.Text.Trim();
            info.SaveProfile = true;
            info.RememberCredential = rememberSecret.IsChecked == true;
        }

        private static bool IsTapFromButton(object? originalSource, TabViewItem tab)
        {
            for (var current = originalSource as DependencyObject;
                 current is not null && !ReferenceEquals(current, tab);
                 current = VisualTreeHelper.GetParent(current))
            {
                if (current is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
                    return true;
            }

            return false;
        }

        private void SwitchSelectedSession()
        {
            // An empty pane has no session to switch to.
            if (SelectedTab is not { } selected)
                return;

            var workspace = WorkspaceOf(selected);
            var keepGlobalPage = _shellState.Mode == AppShellMode.Global &&
                (_shellState.IsDetailsPaneOpen || _shellState.IsFullPageVisible);
            if (_shellState.Mode == AppShellMode.Global && !keepGlobalPage)
            {
                ActivateSelectedSession();
                return;
            }

            _navigation.SwitchSession(workspace?.ViewModel);
            SyncPanes();
            if (keepGlobalPage)
            {
                // Global tools already own the supporting pane. Keep only the shell
                // in the new workspace so its old session tools do not compete for space.
                workspace?.NavigateTo(SessionWorkspaceSection.Terminal);
                return;
            }

            var section = _navigation.SessionSection;
            HideDetailsPane();
            if (workspace is not null)
            {
                workspace.NavigateTo(section);
                return;
            }

            // Files and saved commands also work for local shells. A local tab keeps
            // the tunnel pane visible with an explanation until an SSH tab is selected.
            if (section == SessionWorkspaceSection.Terminal)
                return;
            RightPanel.Content = section switch
            {
                SessionWorkspaceSection.Files => GetGlobalPage(AppGlobalPage.Transfers),
                SessionWorkspaceSection.Commands => GetGlobalPage(AppGlobalPage.Commands),
                _ => new Border
                {
                    Padding = new Thickness(20),
                    Child = new TextBlock
                    {
                        Text = Helpers.Loc.T("터널을 관리하려면 SSH 셸 탭을 선택하세요.",
                            "Select an SSH shell tab to manage tunnels."),
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Helpers.ThemeResources.Brush(Root, "TextMuted"),
                    },
                },
            };
            ShowDetailsPane();
        }

        private void ActivateSelectedSession()
        {
            if (OpenTabs.Count == 0)
            {
                NavigateGlobal(AppGlobalPage.Home);
                return;
            }

            ClearCachedHomeSecrets();
            _isMultiView = false;
            MultiGrid.Visibility = Visibility.Collapsed;
            HideDetailsPane();
            LeftNav.SelectedItem = null;
            _navigation.ActivateSession(WorkspaceOf(SelectedTab)?.ViewModel);
            SyncPanes();
        }

        private void ActivateWorkspace(
            SessionWorkspaceView workspace,
            SessionWorkspaceSection section)
        {
            ArgumentNullException.ThrowIfNull(workspace);
            ClearCachedHomeSecrets();
            _isMultiView = false;
            MultiGrid.Visibility = Visibility.Collapsed;
            HideDetailsPane();
            LeftNav.SelectedItem = null;
            workspace.NavigateTo(section);
            _navigation.NavigateWorkspace(workspace.ViewModel, section);
            UpdateSessionArea();
            QueueRightPanelState();
        }

        private void SessionWorkspace_SectionChanged(object? sender, SessionWorkspaceSection section)
        {
            QueueRightPanelState();
            if (section == SessionWorkspaceSection.Terminal || sender is not SessionWorkspaceView workspace ||
                SelectedTab is not { DataContext: SessionView selected } ||
                !ReferenceEquals(selected, workspace.SessionView))
                return;

            ClearCachedHomeSecrets();
            _isMultiView = false;
            HideDetailsPane();
            LeftNav.SelectedItem = null;
            _navigation.ActivateSession(workspace.ViewModel);
            UpdateSessionArea();
        }

        private void SessionWorkspace_TerminalActivationRequested(object? sender, EventArgs e)
        {
            if (sender is not SessionWorkspaceView workspace)
                return;
            var tab = OpenTabs
                .FirstOrDefault(item => ReferenceEquals(item.DataContext, workspace.SessionView));
            if (tab is null)
                return;
            SelectTab(tab);
            ActivateWorkspace(workspace, SessionWorkspaceSection.Terminal);
            QueueActivePaneFocus(force: true);
        }

        private void ClearCachedHomeSecrets()
        {
            if (_shellState.Mode == AppShellMode.Global &&
                _shellState.GlobalPage == AppGlobalPage.Home)
            {
                _homeDashboard?.ClearTransientSecrets();
            }
        }

        private void UpdateSessionArea()
        {
            if (RightPanel.Content is TransfersDashboardPanel transfers)
                RefreshTransferTargets(transfers);
            var fullPage = _shellState.IsFullPageVisible;
            FullPageOverlay.Visibility = fullPage ? Visibility.Visible : Visibility.Collapsed;
            SyncPanes();
            MultiGrid.Visibility = _isMultiView ? Visibility.Visible : Visibility.Collapsed;

            // A tab can be reselected before WinUI delivers Unloaded.
            var target = ActiveTerminal();
            if (!ReferenceEquals(_pasteTarget, target))
            {
                if (_pasteTarget is not null) _pasteTarget.CaptureAvailabilityChanged -= RefreshCapture;
                _pasteTarget?.SetPasteActive(false);
                _pasteTarget = target;
                _pasteTarget?.SetPasteActive(true);
                if (_pasteTarget is not null) _pasteTarget.CaptureAvailabilityChanged += RefreshCapture;
            }
            RefreshCapture();

            // Only startup opens a shell by itself. A window whose last tab closed stays empty (#199).
            NoSessionTitle.Text = _closedLastTab
                ? Helpers.Loc.T("열린 세션이 없습니다", "No open sessions")
                : Helpers.Loc.T("로컬 셸을 시작하는 중입니다", "Starting the local shell");
            NoSessionState.Visibility = _shellState.IsSessionContentVisible && _panes.PaneCount == 1 && OpenTabs.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            // Multi 그리드가 보이는 중이면 열린 세션 목록으로 갱신
            if (_isMultiView)
                MultiGrid.SetSessions(GetOpenTerminalViews());

        }

        private List<SessionView> GetOpenSessionViews() =>
            OpenTabs.Select(tab => tab.DataContext).OfType<SessionView>().ToList();

        private List<LocalTerminalView> GetOpenLocalTerminalViews() =>
            OpenTabs.Select(tab => tab.DataContext).OfType<LocalTerminalView>().ToList();

        private List<FrameworkElement> GetOpenTerminalViews() =>
            OpenTabs.Select(tab => tab.DataContext).Where(view => view is SessionView or LocalTerminalView)
                .Cast<FrameworkElement>().ToList();

        // ── 설정 창 ──

        private void OpenSettingWindow()
        {
            SelectNavigationItem("Settings");
        }

        private void OpenTroubleshooting()
        {
            SelectNavigationItem("Settings");
            CreateEmbeddedSettingsPanel().NavigateToSection("Troubleshooting");
        }

        private IReadOnlyList<SupportBundleTarget> CreateSupportBundleTargets()
        {
            var targets = new List<SupportBundleTarget>();
            var openSessions = GetOpenSessionViews()
                .Select(view => view.Session)
                .ToList();
            if (ActiveSession is { } activeSession)
            {
                openSessions.Remove(activeSession);
                openSessions.Insert(0, activeSession);
            }
            else if (openSessions.Count > 1)
            {
                var mostRecentSession = openSessions[^1];
                openSessions.RemoveAt(openSessions.Count - 1);
                openSessions.Insert(0, mostRecentSession);
            }

            foreach (var session in openSessions)
                targets.Add(BuildSupportBundleTarget(session));

            if (_lastFailedSupportContext is { } retained &&
                !targets.Any(target => string.Equals(
                    target.CorrelationId,
                    retained.CorrelationId,
                    StringComparison.Ordinal)))
            {
                var preview = PreviewSupportBundleDiagnostics(
                    retained.CorrelationId,
                    retained.StableErrorCode,
                    retained.FallbackFailureStage);
                if (preview.StableErrorCode == ConnectionDiagnosticErrorCodes.None)
                {
                    _lastFailedSupportContext = null;
                    _lastFailedSupportOccurredUtc = DateTimeOffset.MinValue;
                    _lastFailedSupportSequence = 0;
                    return targets;
                }

                var refreshedContext = retained with
                {
                    StableErrorCode = preview.StableErrorCode,
                    FallbackFailureStage = preview.FailureStage ?? retained.FallbackFailureStage,
                    ExpectedDiagnosticSnapshotSha256 = preview.SnapshotSha256,
                };
                _lastFailedSupportContext = refreshedContext;
                var retainedTitle = Helpers.Loc.T(
                    "마지막 실패 연결 시도",
                    "Last failed connection attempt");
                var endpoint = Helpers.Loc.T(
                    "보존하지 않음 (탭 닫힘 또는 연결 전 실패)",
                    "Not retained (closed tab or preflight failure)");
                targets.Add(new SupportBundleTarget(
                    retainedTitle,
                    retainedTitle,
                    endpoint,
                    FormatSupportBundleStatus(preview),
                    preview.StableErrorCode,
                    refreshedContext.CorrelationId,
                    preview.EventCount,
                    refreshedContext));
            }

            return targets;
        }

        private SupportBundleTarget BuildSupportBundleTarget(ISshSession session)
        {
            var fallbackDiagnostic = SelectFallbackDiagnostic(session);
            var preview = PreviewSupportBundleDiagnostics(
                session.CorrelationContext.CorrelationId,
                fallbackDiagnostic?.ErrorCode ?? ConnectionDiagnosticErrorCodes.None,
                fallbackDiagnostic?.Stage);
            var statusText = preview.FailureStage is null
                ? LocalizeSessionState(session.State)
                : FormatSupportBundleStatus(preview);
            var endpoint = HostEndpointIdentity.Create(
                session.Info.Host,
                session.Info.Port).Value;
            var sessionTitle = string.IsNullOrWhiteSpace(session.Info.Title)
                ? Helpers.Loc.T("SSH 연결", "SSH connection")
                : session.Info.Title;
            var context = BuildSupportBundleContext(
                session.CorrelationContext.RouteType,
                session.Info.AuthMethod,
                preview.StableErrorCode,
                session.CorrelationContext.CorrelationId,
                preview.FailureStage,
                preview.SnapshotSha256);

            return new SupportBundleTarget(
                $"{sessionTitle} — {endpoint}",
                sessionTitle,
                endpoint,
                statusText,
                preview.StableErrorCode,
                session.CorrelationContext.CorrelationId,
                preview.EventCount,
                context);
        }

        private void RememberFailedSupportContext(
            ISshSession session,
            string? fallbackErrorCode = null,
            bool allowUnsequencedOverwrite = true)
        {
            var fallbackDiagnostic = SelectFallbackDiagnostic(session);
            RememberFailedSupportContext(
                session.CorrelationContext.RouteType,
                session.Info.AuthMethod,
                fallbackErrorCode ?? fallbackDiagnostic?.ErrorCode ??
                    ConnectionDiagnosticErrorCodes.None,
                fallbackDiagnostic?.Stage,
                session.CorrelationContext.CorrelationId,
                allowUnsequencedOverwrite);
        }

        private void RememberFailedSupportContext(
            ConnectionRouteType routeType,
            SshAuthMethod authenticationType,
            string fallbackErrorCode,
            ConnectionDiagnosticStage? fallbackFailureStage,
            string correlationId,
            bool allowUnsequencedOverwrite)
        {
            var preview = PreviewSupportBundleDiagnostics(
                correlationId,
                fallbackErrorCode,
                fallbackFailureStage);
            if (preview.StableErrorCode == ConnectionDiagnosticErrorCodes.None)
                return;

            var occurredUtc = preview.FailureTimestampUtc ?? DateTimeOffset.UtcNow;
            var sequence = preview.FailureSequence ?? 0;
            if (sequence > 0 && _lastFailedSupportSequence > 0)
            {
                if (sequence <= _lastFailedSupportSequence)
                    return;
            }
            else
            {
                if (!allowUnsequencedOverwrite &&
                    _lastFailedSupportContext is not null &&
                    !string.Equals(
                        _lastFailedSupportContext.CorrelationId,
                        correlationId,
                        StringComparison.Ordinal))
                {
                    return;
                }
                if (occurredUtc < _lastFailedSupportOccurredUtc ||
                    (occurredUtc == _lastFailedSupportOccurredUtc &&
                     sequence <= _lastFailedSupportSequence))
                {
                    return;
                }
            }

            _lastFailedSupportContext = BuildSupportBundleContext(
                routeType,
                authenticationType,
                preview.StableErrorCode,
                correlationId,
                preview.FailureStage ?? fallbackFailureStage,
                preview.SnapshotSha256);
            _lastFailedSupportOccurredUtc = occurredUtc;
            _lastFailedSupportSequence = sequence;
        }

        private static ConnectionDiagnosticResult? SelectFallbackDiagnostic(
            ISshSession session)
        {
            static bool IsFailure(ConnectionDiagnosticResult? result) => result?.Status is
                ConnectionDiagnosticStatus.Failed or ConnectionDiagnosticStatus.Cancelled;

            if (session.State == SessionState.Failed && IsFailure(session.LastDiagnostic))
                return session.LastDiagnostic;
            if (session.SftpState == SftpConnectionState.Unavailable &&
                IsFailure(session.LastSftpDiagnostic))
            {
                return session.LastSftpDiagnostic;
            }
            if (IsFailure(session.LastDiagnostic))
                return session.LastDiagnostic;
            return IsFailure(session.LastSftpDiagnostic)
                ? session.LastSftpDiagnostic
                : null;
        }

        private static SupportBundleDiagnosticPreview PreviewSupportBundleDiagnostics(
            string correlationId,
            string fallbackErrorCode,
            ConnectionDiagnosticStage? fallbackFailureStage)
        {
            var service = new SupportBundleService(ConnectionDiagnosticEventStore.Shared);
            var eventPreview = service.Preview(correlationId);
            if (eventPreview.StableErrorCode != ConnectionDiagnosticErrorCodes.None ||
                string.IsNullOrWhiteSpace(fallbackErrorCode) ||
                fallbackErrorCode == ConnectionDiagnosticErrorCodes.None)
            {
                return eventPreview;
            }

            try
            {
                return service.Preview(
                    correlationId,
                    fallbackErrorCode,
                    fallbackFailureStage);
            }
            catch (SupportBundleDiagnosticCodeMismatchException)
            {
                // A new failure can be appended between the event-only preview and
                // the stage-aware fallback preview. Re-snapshot without the stale
                // fallback so target enumeration remains safe and event-authoritative.
                return service.Preview(correlationId);
            }
        }

        private static string FormatSupportBundleStatus(
            SupportBundleDiagnosticPreview preview) => preview.FailureStage is { } stage &&
                                                        preview.FailureStatus is { } status
            ? $"{LocalizeDiagnosticStage(stage)} · {LocalizeDiagnosticStatus(status)}"
            : Helpers.Loc.T("실패 진단 보존됨", "Failure diagnostics retained");

        private static string LocalizeSessionState(SessionState state) => state switch
        {
            SessionState.Idle => Helpers.Loc.T("대기 중", "Idle"),
            SessionState.Connecting => Helpers.Loc.T("연결 중", "Connecting"),
            SessionState.Connected => Helpers.Loc.T("연결됨", "Connected"),
            SessionState.Disconnecting => Helpers.Loc.T("연결 종료 중", "Disconnecting"),
            SessionState.Disconnected => Helpers.Loc.T("연결 종료됨", "Disconnected"),
            SessionState.Failed => Helpers.Loc.T("실패", "Failed"),
            _ => state.ToString(),
        };

        private static SupportBundleContext BuildSupportBundleContext(
            ConnectionRouteType routeType,
            SshAuthMethod authenticationType,
            string stableErrorCode,
            string correlationId,
            ConnectionDiagnosticStage? fallbackFailureStage,
            string expectedDiagnosticSnapshotSha256)
        {
            var build = !string.IsNullOrWhiteSpace(Helpers.AppReleaseInfo.Commit)
                ? Helpers.AppReleaseInfo.Commit
                : !string.IsNullOrWhiteSpace(Helpers.AppReleaseInfo.BuildMetadata)
                    ? Helpers.AppReleaseInfo.BuildMetadata
                    : "local";
            return new SupportBundleContext(
                Helpers.AppReleaseInfo.Version,
                build,
                Environment.OSVersion.Version.ToString(),
                RuntimeInformation.ProcessArchitecture,
                routeType,
                authenticationType,
                stableErrorCode,
                correlationId,
                SettingsService.SchemaVersion,
                fallbackFailureStage,
                expectedDiagnosticSnapshotSha256);
        }

        private void ApplySettingsChanges(SettingChangeKind changes)
        {
            if (changes.HasFlag(SettingChangeKind.TerminalAppearance) ||
                changes.HasFlag(SettingChangeKind.Theme) ||
                changes.HasFlag(SettingChangeKind.TerminalMode) ||
                changes.HasFlag(SettingChangeKind.TerminalFeatures))
            {
                foreach (var workspace in _sessionWorkspaces.Values)
                    workspace.ReapplyTerminalSettings();

                if (changes.HasFlag(SettingChangeKind.TerminalAppearance) || changes.HasFlag(SettingChangeKind.Theme))
                {
                    foreach (var localView in GetOpenLocalTerminalViews())
                        localView.ApplyTerminalSettings();
                }
            }

            if (changes.HasFlag(SettingChangeKind.Language))
            {
                Bindings.Update();
                foreach (var workspace in _sessionWorkspaces.Values)
                    workspace.RefreshLanguage();
                foreach (var localView in GetOpenLocalTerminalViews())
                    localView.RefreshLanguage();
                foreach (var pane in _paneViews.Values)
                    pane.RefreshLanguage();
                foreach (var handle in PaneArea.Children.OfType<PaneBoundaryHandle>())
                    handle.RefreshLanguage();
                MultiGrid.RefreshLanguage();
                UpdatePanelTitle();
                _homeDashboard?.RefreshLanguage();
                foreach (var hosts in _hostPanels)
                    hosts.RefreshLanguage();
                if (_globalPages.TryGetValue(AppGlobalPage.Transfers, out var transferPage) &&
                    transferPage is TransfersDashboardPanel transfers)
                {
                    transfers.RefreshLanguage();
                }
                if (_globalPages.TryGetValue(AppGlobalPage.Commands, out var commandsPage) &&
                    commandsPage is CommandsDashboardPanel commands)
                {
                    commands.RefreshLanguage();
                }
                _multiCommandPanel?.RefreshLanguage();
                if (_globalPages.TryGetValue(AppGlobalPage.Assistant, out var chatPage) && chatPage is ChatWorkspace chats)
                    chats.RefreshLanguage();

                // 입력 중인 Home 폼이나 검색 상태를 잃지 않고 현재 패널의
                // one-time localization binding만 다시 평가한다.
                switch (RightPanel.Content)
                {
                    case HomePanel localizedHome: localizedHome.RefreshLanguage(); break;
                    case HostListPanel localizedHistory: localizedHistory.RefreshLanguage(); break;
                    case FileTreePanel localizedFiles: localizedFiles.RefreshLanguage(); break;
                    case CommandPanel localizedCommands: localizedCommands.RefreshLanguage(); break;
                    case MultiCommandPanel localizedMulti: localizedMulti.RefreshLanguage(); break;
                    case ConnectionLogPanel localizedLogs: localizedLogs.RefreshLanguage(); break;
                }
            }

            var applyDefaultPort = (changes & SettingChangeKind.ConnectionPort) != 0;
            var applyDefaultKeepAlive = (changes & SettingChangeKind.ConnectionKeepAlive) != 0;
            if (applyDefaultPort || applyDefaultKeepAlive)
                _homeDashboard?.ApplyConnectionDefaults(applyDefaultPort, applyDefaultKeepAlive);

            if (changes.HasFlag(SettingChangeKind.History) ||
                changes.HasFlag(SettingChangeKind.HostProfiles))
            {
                _homeDashboard?.RefreshRecentCommands();
                foreach (var hosts in _hostPanels)
                    hosts.RefreshFromStore();
            }

            if (changes.HasFlag(SettingChangeKind.Chats) &&
                _globalPages.TryGetValue(AppGlobalPage.Assistant, out var savedPage) && savedPage is ChatWorkspace savedChats)
                savedChats.ClearSavedChats(clearKeys: changes.HasFlag(SettingChangeKind.Database));

            if (changes.HasFlag(SettingChangeKind.Database))
            {
                foreach (var view in GetOpenSessionViews())
                    view.RefreshSavedCommandSuggestions();
            }

            if (changes.HasFlag(SettingChangeKind.Window))
                ApplyWindowSizesFromSettings();

            if (changes.HasFlag(SettingChangeKind.Workspace))
            {
                if (SettingsService.Current.RestoreWorkspaceOnStartup)
                    SaveWorkspaceSnapshotNow();
                else
                {
                    _workspaceSaveTimer?.Stop();
                    WorkspaceStateStore.Clear();
                }
            }
        }

        // 설정 패널에서 저장한 창 크기 숫자를 즉시 반영
        private void ApplyWindowSizesFromSettings()
        {
            var s = SettingsService.Current;

            // A field that is still automatic keeps what the window has now.
            if (s.MainWindowWidth > 0 || s.MainWindowHeight > 0)
                Helpers.WindowSizePersistence.ResizeClient(AppWindow, new SizeInt32(
                    s.MainWindowWidth > 0 ? s.MainWindowWidth : AppWindow.ClientSize.Width,
                    s.MainWindowHeight > 0 ? s.MainWindowHeight : AppWindow.ClientSize.Height));

            // Remember the preferred tool width without covering the central shell.
            _detailsPaneWidth.Restore(s.RightPanelWidth);
            UpdateDetailsPaneWidth();
        }
    }
}
