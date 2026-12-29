using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Commands;
using sutty.Core.Models;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.Controls;
using sutty.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

/// <summary>
/// A Windows-local PowerShell tab backed by ConPTY and the package-local terminal renderer.
/// Local processes remain isolated from SSH/SFTP session ownership.
/// </summary>
public sealed partial class LocalTerminalView : UserControl
{
    private readonly LocalTerminalLaunchPlan? _launchPlan;
    private readonly string? _telnetEndpoint;
    private readonly ILocalWorkingDirectoryTerminal? _workingDirectorySource;
    private string _lastNotifiedWorkingDirectory = string.Empty;
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly ShellTabLifetimePolicy _shellLifetime = new();
    // DRAFT (#300): inline suggestions in this terminal.
    private readonly sutty.UI.Services.TerminalAutosuggestBinding _autosuggest;
    private readonly SemaphoreSlim _broadcastCommandGate = new(1, 1);
    private readonly object _broadcastCaptureGate = new();
    private TerminalBroadcastCapture? _broadcastCapture;
    // R16, Telnet only: how this session's text is read and written. Null is UTF-8.
    // Decoding keeps half a character between chunks, so it only happens under _textEncodingGate.
    private readonly object _textEncodingGate = new();
    private TerminalTextEncoding? _textEncoding;
    private string _encodingName = TerminalTextEncoding.Utf8;
    private bool _terminalResizeInProgress;
    private int _directLaunchAttempted;
    private int _closed;
    private TerminalSize _requestedTerminalSize = new(120, 40, 0, 0);

    /// <summary>Raised when xterm consumes an application-level shortcut.</summary>
    public event EventHandler<TerminalAppShortcutRequest>? AppShortcutRequested;

    public LocalTerminalView()
        : this(LocalShellKind.PowerShell)
    {
    }

    public LocalTerminalView(LocalShellKind shellKind)
        : this(new WindowsConPtyTerminal(shellKind,
            loadProfile: SettingsService.Current.LoadLocalShellProfile), null, shellKind)
    {
    }

    /// <summary>
    /// Opens an already-validated local connection command directly inside this
    /// ConPTY tab. The command is not replayed during workspace restore.
    /// </summary>
    public LocalTerminalView(LocalTerminalLaunchPlan launchPlan)
        : this(
            new WindowsConPtyTerminal(launchPlan ?? throw new ArgumentNullException(nameof(launchPlan))),
            launchPlan)
    {
    }

    public LocalTerminalView(IInteractiveTerminal terminal)
        : this(terminal, null)
    {
    }

    /// <summary>
    /// One plaintext Telnet connection shown with the same renderer. The endpoint is
    /// display text only. Like a direct command tab it is opened once and never
    /// restored. Only the user reconnects it, which opens a new tab.
    /// </summary>
    public LocalTerminalView(TelnetTerminal terminal, string endpoint, SshConnectionInfo connection)
        : this(terminal, null, LocalShellKind.PowerShell, endpoint)
    {
        TelnetConnection = connection;
        // A reconnected session goes on with what its last tab had.
        if (connection.TerminalEncoding is { } encoding) SetTerminalEncoding(encoding);
    }

    internal string EncodingName => _encodingName;

    /// <summary>What a Telnet tab connects to, and the saved host it belongs to. Holds no secret.</summary>
    internal SshConnectionInfo? TelnetConnection { get; }

    /// <summary>The user asks for a new connection to the same Telnet server.</summary>
    public event EventHandler? ReconnectRequested;

    /// <summary>A Telnet connection that ended or was never made.</summary>
    internal bool CanReconnect => IsTelnet && Volatile.Read(ref _closed) == 0 &&
        (Terminal.TerminalState == TerminalState.Failed || _shellLifetime.HasEnded);

    /// <summary>The connection was open once, so this tab can hold output worth keeping.</summary>
    internal bool WasConnected => !_shellLifetime.CanStartAutomatically;

    internal void RequestReconnect()
    {
        if (CanReconnect) ReconnectRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ReconnectButton_Click(object sender, RoutedEventArgs e) => RequestReconnect();

    private LocalTerminalView(
        IInteractiveTerminal terminal,
        LocalTerminalLaunchPlan? launchPlan,
        LocalShellKind shellKind = LocalShellKind.PowerShell,
        string? telnetEndpoint = null)
    {
        Terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        _telnetEndpoint = telnetEndpoint;
        _shellLifetime.ObserveTerminal(Terminal.TerminalState);
        _workingDirectorySource = terminal as ILocalWorkingDirectoryTerminal;
        _launchPlan = launchPlan;
        ShellKind = shellKind;
        InitializeComponent();
        _autosuggest = new sutty.UI.Services.TerminalAutosuggestBinding(TerminalSurface);
        UpdateAutosuggestTarget();
        TerminalSurface.UsesConPty = Terminal is WindowsConPtyTerminal;
        SizeChanged += (_, args) =>
        {
            StatusPill.Visibility = args.NewSize.Width < 460 ? Visibility.Collapsed : Visibility.Visible;
            UpdateSubtitleLine();
        };
        // A Telnet shell reports its directory in its title, as an SSH shell does.
        if (IsTelnet)
            TerminalSurface.TitlePathChanged += (_, path) =>
                ShowTerminalPath(Terminal.TerminalState == TerminalState.Open ? path : "");
        else
            ShowTerminalPath(WorkingDirectory);

        Terminal.TerminalStateChanged += OnTerminalStateChanged;
        Terminal.TerminalDataReceived += OnTerminalDataReceived;
        if (_workingDirectorySource is not null)
            _workingDirectorySource.WorkingDirectoryChanged += OnWorkingDirectoryChanged;
        TerminalSurface.InputReceived += (_, data) => _ = SendTerminalBytesAsync(data);
        // R16: only a remote session has an encoding of its own. A local shell stays UTF-8.
        if (IsTelnet)
        {
            EncodingButton.Visibility = Visibility.Visible;
            TerminalSurface.InputNotRepresentable += (_, name) =>
                TerminalEncodingMenu.ShowNotSent(EncodingButton, name);
            TerminalEncodingMenu.Attach(EncodingButton, () => _encodingName, SetTerminalEncoding);
            SetTerminalEncoding(SettingsService.Current.TerminalEncoding);
        }
        TerminalSurface.AppShortcutRequested += (_, request) =>
            AppShortcutRequested?.Invoke(this, request);
        TerminalSurface.TerminalSizeChanged += TerminalSurface_TerminalSizeChanged;
        TerminalSurface.ScreenCopyCompleted += (_, result) =>
            ClipboardHelper.ShowScreenCopyResult(CopyScreenButton, result);
        TerminalSurface.RendererFailed += (_, message) =>
        {
            TerminalStatusText.Text = Loc.T("터미널 렌더러 오류", "Terminal renderer error");
            ToolTipService.SetToolTip(StatusPill, message);
        };

        ApplyTerminalSettings();
        RefreshLanguage();
        UpdateTerminalStatus(Terminal.TerminalState);
        ActualThemeChanged += (_, _) => UpdateTerminalStatus(Terminal.TerminalState);
    }

    public IInteractiveTerminal Terminal { get; }

    /// <summary>The shell's current filesystem location, or empty until it is known.</summary>
    public string WorkingDirectory => _workingDirectorySource?.WorkingDirectory ?? string.Empty;

    /// <summary>Raised on the UI thread after the shell reports a different location.</summary>
    public event EventHandler<string>? WorkingDirectoryChanged;

    public LocalShellKind ShellKind { get; }
    public string DisplayTitle => _telnetEndpoint ?? _launchPlan?.LaunchTitle ??
        (ShellKind == LocalShellKind.CommandPrompt ? "CMD" : "PowerShell");

    /// <summary>A plaintext Telnet connection. It has no SFTP, tunnels or batch commands.</summary>
    public bool IsTelnet => _telnetEndpoint is not null;

    /// <summary>The shell in this terminal runs on a server, so its end can also be a lost connection.</summary>
    public bool IsRemoteShell => IsTelnet || _launchPlan?.Kind == LocalTerminalLaunchKind.OpenSsh;

    /// <summary>
    /// This terminal is not a local shell and not a Sutty SSH session: an external
    /// program or a Telnet connection owns it.
    /// </summary>
    public bool IsExternalCommand => _launchPlan is not null || IsTelnet;

    /// <summary>
    /// Multi-tab batch commands type into the foreground program. Never into a Telnet
    /// peer. One saved command sent to this tab alone uses <see cref="SendCommandLineAsync"/>.
    /// </summary>
    public bool AllowsBroadcast => !IsTelnet;
    public string ConnectionKindText => IsTelnet
        ? "Telnet"
        : _launchPlan?.Kind == LocalTerminalLaunchKind.OpenSsh
        ? Loc.T("외부 SSH · 터미널 전용", "External SSH · terminal only")
        : IsExternalCommand
            ? Loc.T("외부 명령 · 터미널 전용", "External command · terminal only")
            : Loc.T("로컬 PC", "Local PC");
    public string ConnectionIdentity => _telnetEndpoint ?? $"{Environment.UserName}@{Environment.MachineName}";

    /// <summary>
    /// Direct command tabs intentionally are not restored: their owner can use
    /// the bounded local history or a favorite to explicitly run them again.
    /// </summary>
    public bool CanRestoreWorkspace => !IsExternalCommand;

    /// <summary>Return keyboard focus to the active local shell.</summary>
    public void FocusTerminal() => TerminalSurface.FocusTerminal();
    internal TerminalRendererControl ChatTerminal => TerminalSurface;

    /// <summary>Apply current terminal font settings to this already-open local tab.</summary>
    public void ApplyTerminalSettings()
    {
        var settings = SettingsService.Current;
        var familyName = string.IsNullOrWhiteSpace(settings.TerminalFontFamily)
            ? "Cascadia Mono"
            : settings.TerminalFontFamily.Trim();
        var family = new FontFamily($"{familyName}, Consolas");
        TitleText.FontFamily = family;
        TerminalPathLabel.FontFamily = family;
        TerminalPathLabel.Refit();
        TerminalStatusText.FontFamily = family;
        TerminalSurface.ApplyCurrentSettings();
        _autosuggest.Refresh();
    }

    // DRAFT (#300). A local shell is used only at the prompts Sutty's own integration marks.
    // A program started by a launch plan and a Telnet host have no such marks, and stay as they are.
    private void UpdateAutosuggestTarget()
    {
        if (IsTelnet || _launchPlan is not null || Terminal is not WindowsConPtyTerminal local)
        {
            _autosuggest.SetTarget(string.Empty, echo: false, null, null);
            return;
        }
        // CMD has no prompt code for the exit status, so nothing is learned there.
        var powerShell = ShellKind == LocalShellKind.PowerShell;
        _autosuggest.SetTarget(powerShell ? "powershell" : "cmd", echo: false,
            local.CommandStatusNonce, powerShell ? "local:powershell" : null);
    }

    /// <summary>Refresh labels that depend on the current Korean/English setting.</summary>
    public void RefreshLanguage()
    {
        TerminalEncodingMenu.RefreshLanguage(EncodingButton);
        var copyLabel = Loc.T("현재 화면 텍스트 복사", "Copy visible screen text");
        AutomationProperties.SetName(CopyScreenButton, copyLabel);
        ReconnectButton.Content = Loc.T("재연결", "Reconnect");
        ToolTipService.SetToolTip(CopyScreenButton, copyLabel);
        if (!IsExternalCommand)
        {
            TitleText.Text = DisplayTitle;
            SubtitleText.Text = Loc.T(
                $"로컬 PC · {ConnectionIdentity} · 로컬 파일",
                $"Local PC · {ConnectionIdentity} · local files");
            AutomationProperties.SetName(TerminalSurface, Loc.T(
                $"로컬 {DisplayTitle} 터미널",
                $"Local {DisplayTitle} terminal"));
        }
        else
        {
            TitleText.Text = DisplayTitle;
            SubtitleText.Text = ConnectionKindText;
            AutomationProperties.SetName(TerminalSurface, IsTelnet
                ? Loc.T("Telnet 터미널", "Telnet terminal")
                : Loc.T(
                "외부 프로그램 터미널 · 원격 파일과 터널 미통합",
                "External program terminal · remote files and tunnels are not integrated"));
        }
        ToolTipService.SetToolTip(SubtitleText, IsTelnet
            ? null
            : IsExternalCommand
            ? Loc.T("외부 프로그램 실행 탭입니다. 원격 SFTP와 터널은 연결되지 않습니다. 호스트를 가져오거나 저장한 호스트로 Sutty SSH에 연결하세요.",
                "This tab runs an external program. Remote SFTP and tunnels are not connected. Import a host or connect to a saved host with Sutty SSH.")
            : SubtitleText.Text);
        UpdateTerminalStatus(Terminal.TerminalState);
    }

    /// <summary>End this tab's shell and console. Unloading alone intentionally does not close it.</summary>
    public async Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        _lifetimeCancellation.Cancel();
        Terminal.TerminalStateChanged -= OnTerminalStateChanged;
        Terminal.TerminalDataReceived -= OnTerminalDataReceived;
        if (_workingDirectorySource is not null)
            _workingDirectorySource.WorkingDirectoryChanged -= OnWorkingDirectoryChanged;
        TerminalSurface.Loaded -= TerminalSurface_Loaded;
        TerminalSurface.TerminalSizeChanged -= TerminalSurface_TerminalSizeChanged;
        AppShortcutRequested = null;
        WorkingDirectoryChanged = null;
        ReconnectRequested = null;
        TerminalSurface.Close();

        try
        {
            await Terminal.CloseTerminalAsync();
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Local terminal close failed: {error}");
        }
    }

    // The directory is on the title's own line. An unknown directory clears it and the
    // description returns below.
    private void ShowTerminalPath(string? path)
    {
        EndpointLine.ShowPath(path);
        UpdateSubtitleLine();
    }

    private void UpdateSubtitleLine()
    {
        var hasPath = TerminalPathLabel.Path.Length > 0;
        SubtitleText.Visibility = hasPath || ActualWidth < 360 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnWorkingDirectoryChanged(object? sender, string path)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (Volatile.Read(ref _closed) != 0)
                return;
            // Read the current source value rather than an older queued event:
            // a close/reopen can replace a shell before the UI drains this queue.
            var current = WorkingDirectory;
            if (string.Equals(_lastNotifiedWorkingDirectory, current, StringComparison.Ordinal))
                return;
            _lastNotifiedWorkingDirectory = current;
            ShowTerminalPath(Terminal.TerminalState == TerminalState.Open ? current : "");
            WorkingDirectoryChanged?.Invoke(this, current);
        });
    }

    private void OnTerminalStateChanged(object? sender, TerminalState state)
    {
        _shellLifetime.ObserveTerminal(state);
        if (Volatile.Read(ref _closed) != 0)
            return;

        if (state is TerminalState.Closed or TerminalState.Failed)
        {
            FailActiveBroadcast(new InvalidOperationException(
                Terminal.LastTerminalError ?? "The local terminal closed during broadcast."));
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (Volatile.Read(ref _closed) != 0)
                return;

            UpdateTerminalStatus(state);
            // Say why, in the tab. A tooltip on the status alone is easy to miss.
            if (IsTelnet && state == TerminalState.Failed)
                TerminalSurface.Write(Encoding.UTF8.GetBytes($"\r\n[sutty: {TelnetFailure()}]\r\n"));
            if (state == TerminalState.Open)
            {
                // Each start of the shell has a new nonce.
                UpdateAutosuggestTarget();
                TerminalSurface.FocusOnReady();
            }
        });
    }

    private void OnTerminalDataReceived(object? sender, TerminalDataReceivedEventArgs args)
    {
        if (Volatile.Read(ref _closed) != 0)
            return;

        var data = args.Data.ToArray();
        CaptureBroadcastOutput(data);
        // Raised by the reader without a lock, so it can wait here for the page.
        TerminalSurface.WaitForRoom();
        // Text of a Telnet server that does not write UTF-8 becomes UTF-8 here, as it arrives.
        lock (_textEncodingGate)
        {
            if (_textEncoding is { } encoding) data = encoding.Decode(data);
        }
        TerminalSurface.Write(data);
    }

    /// <summary>
    /// Changes the encoding of this Telnet session only, without reconnecting. It applies to
    /// what arrives and what is typed from now on; the screen and scrollback stay as they are.
    /// </summary>
    private void SetTerminalEncoding(string? name)
    {
        name = TerminalTextEncoding.Normalize(name);
        var encoding = name == TerminalTextEncoding.Utf8 ? null : new TerminalTextEncoding(name);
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

    /// <summary>Start the tab even while the Multi Command grid covers its renderer.</summary>
    public Task StartAsync() => EnsureTerminalStartedAsync();

    private async Task EnsureTerminalStartedAsync()
    {
        if (Volatile.Read(ref _closed) != 0 ||
            Terminal.TerminalState is TerminalState.Open or TerminalState.Opening ||
            !_shellLifetime.CanStartAutomatically)
        {
            return;
        }

        // Tab selection can reload this view after a process exits or fails.
        // A saved command is one explicit launch, so reloading must preserve its
        // final output instead of silently starting another connection.
        if (IsExternalCommand && Interlocked.Exchange(ref _directLaunchAttempted, 1) != 0)
            return;

        _requestedTerminalSize = TerminalSurface.ViewportSize;
        // Only here, before anything can arrive. The Opening notice is handled later, when the
        // first output of a fast connection is already waiting for the page.
        ResetTerminal();

        try
        {
            var opened = _requestedTerminalSize;
            await Terminal.OpenTerminalAsync(opened, _lifetimeCancellation.Token);
            // The page can report its real size while the shell is still opening.
            if (_requestedTerminalSize != opened) _ = ResizeTerminalToLatestAsync();
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            // The owning tab is closing.
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Local terminal open failed: {error}");
            UpdateTerminalStatus(Terminal.TerminalState);
        }
    }

    private async Task SendTerminalBytesAsync(byte[] bytes)
    {
        if (Volatile.Read(ref _closed) != 0 ||
            Terminal.TerminalState != TerminalState.Open ||
            bytes.Length == 0)
        {
            return;
        }

        try
        {
            await Terminal.SendTerminalInputAsync(
                bytes,
                _lifetimeCancellation.Token);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            // The owning tab is closing.
        }
        catch (InvalidOperationException) when (Terminal.TerminalState != TerminalState.Open)
        {
            // The shell exited between the state check and the write.
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Local terminal input failed: {error}");
            UpdateTerminalStatus(Terminal.TerminalState);
        }
    }

    private void CopyScreen_Click(object sender, RoutedEventArgs e)
    {
        if (Volatile.Read(ref _closed) != 0) return;
        TerminalSurface.CopyVisibleScreen();
    }

    /// <summary>
    /// Types one saved command into this tab followed by one Enter, exactly once. The
    /// caller picks the tab when the user clicks. Nothing is retried, replayed after a
    /// reconnect or redirected to another tab, and no markers are added to the input.
    /// </summary>
    public async Task SendCommandLineAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (Volatile.Read(ref _closed) != 0 || Terminal.TerminalState != TerminalState.Open)
            throw new InvalidOperationException(Loc.T(
                "연결이 열려 있지 않아 명령을 보내지 않았습니다.",
                "The connection is not open, so the command was not sent."));
        var line = ClipboardHelper.NormalizeTerminalPaste(command).TrimEnd('\r') + "\r";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetimeCancellation.Token, cancellationToken);
        byte[] bytes;
        if (_textEncoding is not { } encoding)
            bytes = Encoding.UTF8.GetBytes(line);
        else if (!encoding.TryEncode(line, out bytes))
            throw new InvalidOperationException(Loc.T(
                $"{encoding.Name} 인코딩으로 쓸 수 없는 문자가 있어 명령을 보내지 않았습니다.",
                $"The command was not sent: it has characters that {encoding.Name} cannot write."));
        await Terminal.SendTerminalInputAsync(bytes, linked.Token);
    }

    /// <summary>
    /// Sends a broadcast command to whichever shell currently owns this ConPTY tab. The
    /// shell may be local PowerShell or a manually opened SSH shell. Portable echo markers
    /// delimit the response without replacing that foreground process.
    /// </summary>
    public async Task<CommandExecutionResult> RunExternalCommandDetailedAsync(
        string command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (!AllowsBroadcast)
            throw new InvalidOperationException("Batch commands are unavailable on this terminal.");
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetimeCancellation.Token,
            cancellationToken);
        await _broadcastCommandGate.WaitAsync(linkedCancellation.Token);
        try
        {
            if (Terminal.TerminalState != TerminalState.Open)
                throw new InvalidOperationException("Local terminal is not open.");

            var startedAt = DateTimeOffset.UtcNow;
            var started = Stopwatch.GetTimestamp();
            var token = Guid.NewGuid().ToString("N");
            var beginMarker = $"__SUTTY_BROADCAST_BEGIN_{token}__";
            var endMarker = $"__SUTTY_BROADCAST_END_{token}__";
            var capture = new TerminalBroadcastCapture(beginMarker, endMarker);
            lock (_broadcastCaptureGate)
                _broadcastCapture = capture;

            var normalizedCommand = ClipboardHelper.NormalizeTerminalPaste(command).TrimEnd('\r');
            var wireInput = $"echo {beginMarker}\r{normalizedCommand}\recho {endMarker}\r";

            try
            {
                await Terminal.SendTerminalInputAsync(
                    Encoding.UTF8.GetBytes(wireInput),
                    linkedCancellation.Token);
                var output = await capture.Completion.WaitAsync(linkedCancellation.Token);
                return new CommandExecutionResult(
                    command,
                    output,
                    "",
                    null,
                    null,
                    startedAt,
                    Stopwatch.GetElapsedTime(started));
            }
            catch (OperationCanceledException) when (
                cancellationToken.IsCancellationRequested &&
                !_lifetimeCancellation.IsCancellationRequested)
            {
                var partialOutput = await InterruptBroadcastAsync(capture);
                return new CommandExecutionResult(
                    command,
                    partialOutput,
                    Loc.T(
                        "브로드캐스트 명령을 취소했습니다.",
                        "The broadcast command was cancelled."),
                    null,
                    "CANCELLED",
                    startedAt,
                    Stopwatch.GetElapsedTime(started));
            }
            finally
            {
                lock (_broadcastCaptureGate)
                {
                    if (ReferenceEquals(_broadcastCapture, capture))
                        _broadcastCapture = null;
                }
            }
        }
        finally
        {
            _broadcastCommandGate.Release();
        }
    }

    private async Task<string> InterruptBroadcastAsync(TerminalBroadcastCapture capture)
    {
        if (Terminal.TerminalState == TerminalState.Open &&
            !_lifetimeCancellation.IsCancellationRequested)
        {
            using var interruptCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token);
            interruptCancellation.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await Terminal.SendTerminalInputAsync(
                    new byte[] { 0x03 },
                    interruptCancellation.Token);
            }
            catch (Exception error) when (error is OperationCanceledException or
                                          InvalidOperationException or IOException)
            {
                Debug.WriteLine($"Broadcast interrupt failed: {error.GetType().Name}");
            }
        }

        try
        {
            return await capture.Completion.WaitAsync(
                TimeSpan.FromSeconds(2),
                _lifetimeCancellation.Token);
        }
        catch (Exception error) when (error is TimeoutException or
                                      OperationCanceledException or
                                      InvalidOperationException)
        {
            Debug.WriteLine($"Broadcast recovery used partial output: {error.GetType().Name}");
            return capture.Snapshot();
        }
    }

    private void FailActiveBroadcast(Exception error)
    {
        TerminalBroadcastCapture? capture;
        lock (_broadcastCaptureGate)
            capture = _broadcastCapture;
        capture?.Fail(error);
    }

    private void CaptureBroadcastOutput(byte[] data)
    {
        TerminalBroadcastCapture? capture;
        lock (_broadcastCaptureGate)
            capture = _broadcastCapture;
        capture?.Feed(data);
    }

    private void TerminalSurface_Loaded(object sender, RoutedEventArgs args)
    {
        if (Volatile.Read(ref _closed) != 0)
            return;

        _requestedTerminalSize = TerminalSurface.ViewportSize;
        TerminalSurface.FocusOnReady();
        _ = EnsureTerminalStartedAsync();
    }

    private void TerminalSurface_TerminalSizeChanged(object? sender, TerminalSize size)
    {
        if (Volatile.Read(ref _closed) != 0) return;
        _requestedTerminalSize = size.Clamp();
        UpdateTerminalStatus(Terminal.TerminalState);

        if (Terminal.TerminalState != TerminalState.Open)
            return;

        // xterm fit events arrive in bursts while the window or splitter is dragged.
        // Keep one worker and coalesce them so ConPTY ends at the latest dimensions.
        if (!_terminalResizeInProgress)
            _ = ResizeTerminalToLatestAsync();
    }

    private async Task ResizeTerminalToLatestAsync()
    {
        if (_terminalResizeInProgress)
            return;

        _terminalResizeInProgress = true;
        var refused = 0;
        try
        {
            while (Volatile.Read(ref _closed) == 0 &&
                   Terminal.TerminalState == TerminalState.Open)
            {
                var pending = _requestedTerminalSize;
                var applied = await Terminal.ResizeTerminalAsync(
                    pending,
                    _lifetimeCancellation.Token);

                if (applied) UpdateTerminalStatus(Terminal.TerminalState);

                // The remote side must end at the size on screen. A newer size that
                // arrived meanwhile is sent next. A refused final size is retried a
                // few times, briefly apart, then left alone.
                if (applied)
                {
                    refused = 0;
                    if (pending == _requestedTerminalSize) break;
                    continue;
                }
                if (++refused >= 4) break;
                await Task.Delay(150, _lifetimeCancellation.Token);
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            // The owning tab is closing.
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Local terminal resize failed: {error}");
        }
        finally
        {
            _terminalResizeInProgress = false;
        }
    }

    private string TelnetFailure() => WasConnected
        ? Loc.T("서버와의 연결이 끊겼습니다. 재연결을 누르면 새로 연결합니다.",
            "The connection to the server was lost. Reconnect opens a new one.")
        : Terminal.LastTerminalError?.Contains("timed out", StringComparison.Ordinal) == true
            ? Loc.T("서버가 응답하지 않아 연결하지 못했습니다. 주소, 포트와 방화벽을 확인하세요.",
                "The server did not answer in time. Check the address, port and firewall.")
            : Loc.T("서버에 연결하지 못했습니다. 주소와 포트, 서버의 Telnet 서비스를 확인하세요.",
                "Could not connect to the server. Check the address, the port and its Telnet service.");

    private void UpdateTerminalStatus(TerminalState state)
    {
        if (Volatile.Read(ref _closed) != 0) return;
        ReconnectButton.Visibility = CanReconnect ? Visibility.Visible : Visibility.Collapsed;
        if (state != TerminalState.Open) ShowTerminalPath("");
        else if (!IsTelnet) ShowTerminalPath(WorkingDirectory);
        var transport = IsTelnet ? "TELNET" : "CONPTY";
        var (pillLabel, statusLabel, resourceKey) = state switch
        {
            TerminalState.Opening =>
                ("STARTING", Loc.T($"{transport} · 시작 중", $"{transport} · starting"), "StatusAmber"),
            TerminalState.Open =>
                ("RUNNING", $"{transport} {_requestedTerminalSize.Columns}\u00D7{_requestedTerminalSize.Rows}", "StatusGreen"),
            TerminalState.Closed or TerminalState.Failed when IsRemoteShell && _shellLifetime.HasEnded =>
                (Loc.T("연결 끊김", "DISCONNECTED"), Loc.T($"{transport} · 연결 끊김", $"{transport} · disconnected"), "StatusRed"),
            TerminalState.Failed =>
                ("FAILED", Loc.T($"{transport} · 오류", $"{transport} · error"), "StatusRed"),
            _ =>
                ("CLOSED", Loc.T($"{transport} · 닫힘", $"{transport} · closed"), "StatusIdle"),
        };

        var foreground = ThemeResources.Brush(this, resourceKey);

        StatusPillText.Text = pillLabel;
        StatusPillText.Foreground = foreground;
        StatusPill.Background = ThemeResources.Brush(this, resourceKey + "Bg");
        TerminalStatusText.Text = statusLabel;
        TerminalStatusText.Foreground = foreground;
        ToolTipService.SetToolTip(
            StatusPill,
            state == TerminalState.Failed
                ? Terminal.LastTerminalError ?? Loc.T("알 수 없는 오류", "Unknown error")
                : null);
    }

}
