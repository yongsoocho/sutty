namespace sutty.Setting;

/// <summary>settings.json에 저장되는 앱 설정. 새 설정은 여기에 프로퍼티만 추가하면 된다.</summary>
public sealed class AppSettings
{
    /// <summary>Theme preset name selected by the user.</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>UI 언어: "ko"(한국어) 또는 "en"(English).</summary>
    public string Language { get; set; } = DefaultLanguage;

    internal static string DefaultLanguage =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? "ko" : "en";

    public string TerminalFontFamily { get; set; } = "Cascadia Mono";
    public int TerminalFontSize { get; set; } = 13;

    /// <summary>Terminal palette id, or FollowApplication to follow the named app palette and ANSI colors.</summary>
    public string TerminalTheme { get; set; } = "FollowApplication";

    /// <summary>xterm cursor shape: underline, bar, or block.</summary>
    public string TerminalCursorStyle { get; set; } = "bar";

    /// <summary>One-time cursor-default migration; later explicit underline selections are preserved.</summary>
    public int TerminalCursorPreferenceVersion { get; set; } = 1;

    public bool TerminalCursorBlink { get; set; } = true;

    /// <summary>Lift terminal text below 3:1 contrast while painting. Off paints every color exactly as sent.</summary>
    public bool TerminalContrastCorrection { get; set; } = true;

    /// <summary>Backspace sends Ctrl+H (0x08) instead of DEL (0x7F), for remote systems whose erase key is ^H.</summary>
    public bool TerminalBackspaceSendsControlH { get; set; }

    /// <summary>Home and End send ESC[1~ and ESC[4~ instead of the xterm sequences.</summary>
    public bool TerminalHomeEndSendsTilde { get; set; }

    /// <summary>
    /// What a new SSH or Telnet session starts with: UTF-8, EUC-KR, CP949 or ISO-8859-1.
    /// Each open session keeps its own, which its menu changes.
    /// </summary>
    public string TerminalEncoding { get; set; } = "UTF-8";

    /// <summary>Splits the active terminal pane to the right. Empty turns the shortcut off; see <see cref="PaneShortcut"/>.</summary>
    public string SplitPaneShortcut { get; set; } = PaneShortcut.DefaultSplit;

    /// <summary>Splits the active terminal pane downward. Empty turns the shortcut off.</summary>
    public string SplitPaneDownShortcut { get; set; } = PaneShortcut.DefaultSplitDown;

    /// <summary>Joins the newest split. Empty turns the shortcut off.</summary>
    public string MergePaneShortcut { get; set; } = PaneShortcut.DefaultMerge;

    // Interactive terminals only. The Commands panel and REPL keep their own preferences.
    public bool TerminalInlineSuggestions { get; set; } = true;
    public string AcceptInlineSuggestionShortcut { get; set; } = PaneShortcut.DefaultAcceptSuggestion;

    /// <summary>Ask before pasting long text into a terminal.</summary>
    public bool TerminalConfirmLongPaste { get; set; } = true;

    /// <summary>Ask when the pasted text has at least this many lines.</summary>
    public int TerminalLongPasteLines { get; set; } = 10;

    /// <summary>Ask when the pasted text has at least this many UTF-16 characters, even on one line.</summary>
    public int TerminalLongPasteCharacters { get; set; } = 1_000;

    /// <summary>Bounded xterm scrollback retained per live terminal.</summary>
    public int TerminalScrollbackLines { get; set; } = 5_000;

    /// <summary>Expose xterm's accessibility tree for screen-reader users.</summary>
    public bool TerminalScreenReaderMode { get; set; }

    /// <summary>Load the user's PowerShell profile in newly opened local terminal tabs.</summary>
    public bool LoadLocalShellProfile { get; set; } = true;

    /// <summary>
    /// The user has read the plaintext warning shown before the first Telnet connection.
    /// Only that dialog sets it. No launch argument can.
    /// </summary>
    public bool TelnetPlaintextAcknowledged { get; set; }

    /// <summary>Close a shell tab after logout or process exit. A tab that lost its connection stays.</summary>
    public bool AutoCloseDisconnectedTabs { get; set; } = true;

    /// <summary>Close Sutty when its last session tab closes. Off keeps the window open.</summary>
    public bool CloseApplicationWithLastSession { get; set; }

    /// <summary>Color JSON/YAML keys, strings, numbers, literals, and comments in REPL cells.</summary>
    public bool EnableStructuredTextHighlighting { get; set; } = true;

    /// <summary>Mark critical/error text red and warning text amber.</summary>
    public bool EnableSeverityHighlighting { get; set; } = true;

    /// <summary>Suggest matching recent and saved commands while entering a REPL command.</summary>
    public bool EnableCommandSuggestions { get; set; } = true;

    /// <summary>Allow Tab, in addition to Right Arrow, to accept a visible suggestion.</summary>
    public bool AcceptSuggestionWithTab { get; set; } = true;

    public int DefaultSshPort { get; set; } = 22;
    public int DefaultKeepAliveSeconds { get; set; } = 30;

    /// <summary>Retry transient SFTP failures such as disconnects and checksum mismatches.</summary>
    public bool SftpRetryEnabled { get; set; } = true;

    public int SftpTransferWorkers { get; set; } = 1;

    /// <summary>Number of retries after the initial SFTP attempt.</summary>
    public int SftpRetryCount { get; set; } = 3;

    /// <summary>SFTP verification policy: SizeOnly or Sha256.</summary>
    public string SftpVerificationMode { get; set; } = "Sha256";

    /// <summary>
    /// Default SFTP collision policy retained with each queued transfer: Ask, Overwrite,
    /// Skip, Rename, or NewerOnly.
    /// </summary>
    public string SftpConflictPolicy { get; set; } = "Ask";

    /// <summary>Local executable only; an empty value uses Windows Notepad.</summary>
    public string ExternalEditorExecutable { get; set; } = "";
    /// <summary>User-authored command-line template; {file} is a quoted local working-copy path.</summary>
    public string ExternalEditorArguments { get; set; } = "{file}";

    /// <summary>Address of the user's vLLM server for AI Chat. Empty means the default local one. Never holds a key.</summary>
    public string VllmServer { get; set; } = "";
    /// <summary>Model last used with that server.</summary>
    public string VllmModel { get; set; } = "";
    public string LastAiProvider { get; set; } = "";
    public string LastAiModel { get; set; } = "";
    public string LastAiEffort { get; set; } = "";

    /// <summary>Home 화면에서 마지막으로 선택한 SSH 인증 방식.</summary>
    public string LastAuthMethod { get; set; } = "Password";

    /// <summary>
    /// 최근 사용한 개인키 파일 경로. 경로만 저장하며 비밀번호와 passphrase는 저장하지 않는다.
    /// </summary>
    public List<string> RecentPrivateKeyPaths { get; set; } = [];

    /// <summary>Home 연결 태그 입력 시 제안할 최근 태그.</summary>
    public List<string> RecentConnectionTags { get; set; } = [];

    private string _terminalMode = "Terminal";

    /// <summary>
    /// 터미널 표시 방식: "Repl"(구조화된 셀) 또는 "Terminal"(대화형 PTY).
    /// 이전 버전의 "Raw" 값은 JSON 역직렬화 시 자동으로 "Terminal"로 마이그레이션한다.
    /// </summary>
    public string TerminalMode
    {
        get => _terminalMode;
        set => _terminalMode = string.Equals(value, "Raw", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "Terminal", StringComparison.OrdinalIgnoreCase)
                ? "Terminal"
                : "Repl";
    }

    /// <summary>접속 히스토리 보관 일수 (append-only 로그, 지난 기록은 삭제).</summary>
    public int HistoryRetentionDays { get; set; } = 60;

    // ── 창 크기 (클라이언트 영역, 물리 px). 0 = 아직 정하지 않음: 1920×1080 논리 크기로 시작한다 ──
    public int MainWindowWidth { get; set; }
    public int MainWindowHeight { get; set; }

    /// <summary>오른쪽 패널 폭 (스플리터 드래그로 조절, 논리 px). 0 = 사용자가 정하지 않음.</summary>
    public int RightPanelWidth { get; set; }

    /// <summary>The right panel was open when the window last closed.</summary>
    public bool RightPanelOpen { get; set; } = true;

    /// <summary>
    /// Last tool shown in the right panel: "Files" or "Commands". Empty means the
    /// default page. Only the panel is restored. No command runs and no connection opens because of this value.
    /// </summary>
    public string RightPanelKind { get; set; } = "";

    /// <summary>Hosts shows one full-width row per host instead of small cards.</summary>
    public bool HostListAsRows { get; set; }

    /// <summary>Remember local tabs and Saved Host ids for the next launch.</summary>
    public bool RestoreWorkspaceOnStartup { get; set; } = true;

    /// <summary>Ask before restoring a local-only workspace. SSH workspaces always require confirmation.</summary>
    public bool ConfirmWorkspaceRestore { get; set; } = true;
}
