using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.Web.WebView2.Core;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.Helpers;
using sutty.UI.Services;
using sutty.UI.Views;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Streams;

namespace sutty.UI.Controls;

/// <summary>
/// Package-local xterm.js renderer hosted in a locked-down WebView2. The control has no
/// network dependency and exposes only a small, validated JSON bridge for PTY bytes,
/// input, resize, search, and clipboard requests.
/// </summary>
public sealed class TerminalRendererControl : UserControl
{
    private const int ProtocolVersion = 1;
    // Each input unit can occupy six JSON characters (\uXXXX), plus the envelope.
    private const int MaxBridgeJsonCharacters = 6 * TerminalPaste.MaxInputLength + 1024;
    private const string VirtualHost = "sutty-terminal.local";
    // Only the packaged page's own start-up is timed: creating the web view, loading the
    // page, and its first applied theme. No connection or sign-in is part of that.
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(20);

    private readonly WebView2 _webView = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _keyboardFocusTimer;
    private readonly Grid _root = new();
    private Border? _loadingOverlay;
    private Storyboard? _loadingPulse;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _startupTimer;
    private bool _started;
    private readonly TerminalOutputQueue _output = new();
    private int _sendQueued;
    private long _inFlightId;
    private long _nextWriteId;
    private bool _resetPending;
    private string? _resetText;
    private bool _rendererReady;
    private bool _initializing;
    private bool _failed;
    private TerminalBridgeMessage? _pendingOptions;
    private readonly TerminalHandoffInput _handoffInput = new();
    private readonly TerminalScreenCopy _screenCopy = new();
    private readonly TerminalPaste _paste = new();
    private ContentDialog? _pasteDialog;
    private int _closed;

    internal void SetPasteActive(bool active)
    {
        _paste.SetActive(active && !IsClosed);
        if (!active)
        {
            _screenCopy.Cancel();
            DismissPasteDialog();
        }
    }

    private void InvalidatePaste()
    {
        _paste.Invalidate();
        DismissPasteDialog();
    }

    // The question is about a terminal that is no longer the paste target.
    private void DismissPasteDialog()
    {
        var dialog = _pasteDialog;
        _pasteDialog = null;
        dialog?.Hide();
    }

    // The page shows its own bubble at the cursor, in the terminal's theme and text size.
    private void ShowPasteLimit() => Post(new TerminalBridgeMessage { Type = "pasteTooLarge" });

    private Task RequestPasteAsync() => _paste.RequestAsync(ClipboardHelper.GetTextAsync, text =>
    {
        if (!IsClosed && IsLoaded)
            Post(new TerminalBridgeMessage { Type = "paste", Text = text });
    }, ConfirmPasteAsync, ShowPasteLimit);

    private async Task<bool> ConfirmPasteAsync(string text)
    {
        var settings = SettingsService.Current;
        if (!LongPaste.NeedsConfirmation(text, settings.TerminalConfirmLongPaste,
            settings.TerminalLongPasteLines, settings.TerminalLongPasteCharacters))
            return true;
        if (IsClosed || XamlRoot is null) return false;

        var lines = LongPaste.CountLines(text);
        var summary = new TextBlock
        {
            Text = Loc.T(
                $"{lines:N0}줄, {text.Length:N0}자를 현재 터미널에 붙여넣습니다. 줄바꿈이 있으면 명령이 바로 실행될 수 있습니다.",
                $"This pastes {lines:N0} line(s), {text.Length:N0} characters into the current terminal. Line breaks can run commands immediately."),
            TextWrapping = TextWrapping.Wrap,
        };
        // Clipboard text can hold secrets, so every question starts with it hidden.
        var preview = new TextBox
        {
            AcceptsReturn = true,
            IsReadOnly = true,
            IsSpellCheckEnabled = false,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily(settings.TerminalFontFamily),
            MaxHeight = 240,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(preview, Loc.T("붙여넣을 내용", "Text to paste"));
        ScrollViewer.SetHorizontalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
        // Not a tab stop until the dialog is open, so the first focus stays on No.
        var toggle = new HyperlinkButton
        {
            Content = Loc.T("내용 보기", "Show text"),
            Padding = new Thickness(0),
            IsTabStop = false,
        };
        toggle.Click += (_, _) =>
        {
            var show = preview.Visibility == Visibility.Collapsed;
            preview.Text = show ? LongPaste.PreviewText(text) : "";
            preview.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = show ? Loc.T("내용 숨기기", "Hide text") : Loc.T("내용 보기", "Show text");
        };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(summary);
        content.Children.Add(toggle);
        content.Children.Add(preview);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("긴 내용을 붙여넣을까요?", "Paste this long text?"),
            Content = content,
            PrimaryButtonText = Loc.T("예", "Yes"),
            CloseButtonText = Loc.T("아니요", "No"),
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.Opened += (_, _) => toggle.IsTabStop = true;
        _pasteDialog = dialog;
        try
        {
            return await dialog.ShowThemedAsync() == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            return false; // Another open dialog must never turn into consent.
        }
        finally
        {
            // A dismissed question belongs to a hidden tab, which must not take focus back.
            if (ReferenceEquals(_pasteDialog, dialog))
            {
                _pasteDialog = null;
                if (IsLoaded) FocusTerminal();
            }
        }
    }

    /// <summary>The shell runs in a Windows pseudo console, which treats a taller window its own way.</summary>
    internal bool UsesConPty { get; set; }

    private bool _paneNavigation;
    private long _moveId;
    private PaneKeyRoute<TerminalRendererControl>? _moveTarget;

    internal bool BeginMove(TerminalRendererControl? active)
    {
        var valid = active != null &&
            (active == this || (_moveTarget is { } previous && previous.Resolve(previous.Id) == active));
        _moveTarget = null;
        return valid;
    }

    internal void RouteMoveKeys(TerminalRendererControl target, Func<TerminalRendererControl?> active)
    {
        _moveTarget = new(_moveId, target, active);
        // An edge or a quick return to this pane produces no blur.
        if (target == this)
            Post(new TerminalBridgeMessage { Type = "moveStay", Id = _moveId });
    }

    internal void SetPaneNavigation(bool enabled)
    {
        if (_paneNavigation == enabled) return;
        _paneNavigation = enabled;
        if (_rendererReady && !IsClosed)
            Post(new TerminalBridgeMessage { Type = "paneNavigation", PaneNavigation = enabled });
    }

    /// <summary>
    /// False while this terminal is on show in a pane the user is not working in. A terminal
    /// takes the keyboard by itself when it opens or is shown again, and must not do so there.
    /// A click still focuses it.
    /// </summary>
    internal bool AllowsFocus { get; set; } = true;

    private bool IsClosed => Volatile.Read(ref _closed) != 0;

    public TerminalRendererControl()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = true;
        _webView.Loaded += (_, _) => CaptureAvailabilityChanged?.Invoke();
        _webView.Unloaded += (_, _) => CaptureAvailabilityChanged?.Invoke();
        _webView.SizeChanged += (_, _) => CaptureAvailabilityChanged?.Invoke();
        _root.Children.Add(_webView);
        ShowLoadingLogo();
        Content = _root;
        Loaded += TerminalRendererControl_Loaded;
        Unloaded += TerminalRendererControl_Unloaded;
        ActualThemeChanged += TerminalRendererControl_ActualThemeChanged;
        CharacterReceived += Control_CharacterReceived;
        _webView.LostFocus += (_, _) => _handoffInput.Reset();
    }

    public event EventHandler<byte[]>? InputReceived;
    /// <summary>Text was not sent because the session's encoding, named here, cannot write a character of it.</summary>
    public event EventHandler<string>? InputNotRepresentable;
    /// <summary>
    /// How typed and pasted text is written for a remote session that does not read UTF-8.
    /// Null is UTF-8. Raw mouse bytes are not text and never pass through it.
    /// </summary>
    public TerminalTextEncoding? InputEncoding { get; set; }
    /// <summary>The person typed or pasted here. Not raised for a terminal's own replies to its program.</summary>
    public event EventHandler? UserInputReceived;
    public event EventHandler<TerminalSize>? TerminalSizeChanged;
    public event EventHandler<string>? TitlePathChanged;
    /// <summary>A shell title named its host. Never raised with an empty name.</summary>
    public event EventHandler<string>? TitleHostReceived;
    public event EventHandler<TerminalAppShortcutRequest>? AppShortcutRequested;
    public event EventHandler? RendererReady;
    public event EventHandler<string>? RendererFailed;
    internal event EventHandler<ScreenCopyResult>? ScreenCopyCompleted;
    public event EventHandler? RecordingStopped;
    /// <summary>Raised before a paste that the user asked for in this terminal is read.</summary>
    internal event EventHandler? PasteRequested;
    /// <summary>
    /// DRAFT (#300). A line this terminal's shell integration reported as successful, already
    /// filtered by the page. Raised only at suggestion level 2.
    /// </summary>
    internal event EventHandler<string>? CommandSucceeded;
    private TerminalBridgeMessage? _autosuggest;

    /// <summary>
    /// DRAFT (#300). Tells the page what it may suggest here. level 0 turns suggestions off.
    /// shell selects the built-in list. echo allows lines without a prompt marker. nonce is the
    /// secret of this session's shell integration, or empty. items are learned commands, best first.
    /// </summary>
    /// <param name="send">False only records the state for a page that loads later.</param>
    internal void ConfigureAutosuggest(int level, string shell, bool echo, string nonce, string[]? items, bool send = true)
    {
        if (IsClosed) return;
        _autosuggest = new TerminalBridgeMessage
        {
            Type = "autosuggest",
            Level = Math.Clamp(level, 0, 2),
            Shell = shell,
            Echo = echo,
            Nonce = nonce,
            Items = items,
        };
        if (send && _rendererReady)
            Post(_autosuggest);
    }

    internal async Task<string> TranscriptActionAsync(string action)
    {
        if (IsClosed || !_rendererReady || _failed || action is not ("start" or "stop" or "clear" or "saved" or "selection"))
            throw new InvalidOperationException();
        var json = await _webView.CoreWebView2.ExecuteScriptAsync($"window.suttyTranscript.{action}()");
        using var result = JsonDocument.Parse(json);
        return result.RootElement.ValueKind switch
        {
            JsonValueKind.True => "",
            JsonValueKind.String => result.RootElement.GetString()!,
            _ => throw new InvalidOperationException(),
        };
    }

    public bool IsRendererReady => _rendererReady;

    internal event Action? CaptureAvailabilityChanged;
    internal bool CanCapture => !IsClosed && _started && _rendererReady && !_failed &&
        _webView.IsLoaded && _webView.ActualWidth > 0 && _webView.ActualHeight > 0;

    // Capture only the active xterm viewport, never the desktop or scrollback.
    internal async Task<byte[]> CapturePngAsync(CancellationToken token)
    {
        if (!CanCapture)
            throw new InvalidOperationException();
        using var stream = new InMemoryRandomAccessStream();
        await _webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream)
            .AsTask(token);
        if (IsClosed || !_webView.IsLoaded || stream.Size == 0) throw new InvalidOperationException();
        if (stream.Size > Core.Plugins.AiAssistantClient.MaxImageBytes) throw new InvalidDataException();
        stream.Seek(0);
        var bytes = new byte[(int)stream.Size];
        await stream.AsStreamForRead().ReadExactlyAsync(bytes, token);
        return bytes;
    }
    public TerminalSize ViewportSize { get; private set; } = new(120, 40);

    /// <summary>Release this tab's renderer. Navigation and Unloaded do not close it.</summary>
    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        _paste.SetActive(false);
        DismissPasteDialog();
        Loaded -= TerminalRendererControl_Loaded;
        Unloaded -= TerminalRendererControl_Unloaded;
        ActualThemeChanged -= TerminalRendererControl_ActualThemeChanged;
        CharacterReceived -= Control_CharacterReceived;
        _keyboardFocusTimer?.Stop();
        _handoffInput.Reset();
        _rendererReady = false;
        StopStartupTimer();
        RemoveLoadingLogo();
        _screenCopy.Cancel();
        _output.Close();
        _inFlightId = 0;
        _pendingOptions = null;
        _resetPending = false;
        _resetText = null;
        _moveTarget = null;
        InputReceived = null;
        UserInputReceived = null;
        TerminalSizeChanged = null;
        TitlePathChanged = null;
        TitleHostReceived = null;
        AppShortcutRequested = null;
        RendererReady = null;
        RendererFailed = null;
        CaptureAvailabilityChanged?.Invoke();
        CaptureAvailabilityChanged = null;
        ScreenCopyCompleted = null;
        RecordingStopped = null;
        PasteRequested = null;

        try
        {
            if (_webView.CoreWebView2 is { } core)
            {
                core.NavigationStarting -= Core_NavigationStarting;
                core.WebMessageReceived -= Core_WebMessageReceived;
                core.ProcessFailed -= Core_ProcessFailed;
            }
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Terminal renderer callback detach failed: {error.GetType().Name}");
        }
        finally
        {
            try { _webView.Close(); }
            catch (Exception error)
            {
                Debug.WriteLine($"Terminal renderer close failed: {error.GetType().Name}");
            }
            Content = null;
        }
    }

    private void TerminalRendererControl_ActualThemeChanged(FrameworkElement sender, object args) =>
        ApplyCurrentSettings();

    /// <summary>Shows output in the order of the calls. Any thread may call it.</summary>
    public void Write(ReadOnlyMemory<byte> data)
    {
        if (IsClosed) return;
        _output.Add(data.ToArray());
        if (DispatcherQueue.HasThreadAccess)
            SendNextWrite();
        else if (Interlocked.Exchange(ref _sendQueued, 1) == 0 && !DispatcherQueue.TryEnqueue(() =>
                 {
                     // First, so that output added from here on asks again.
                     Interlocked.Exchange(ref _sendQueued, 0);
                     SendNextWrite();
                 }))
            _output.Close(); // The window is gone.
    }

    /// <summary>
    /// Holds the thread that reads the shell while the page is behind. The UI thread never waits:
    /// it is the one that moves the output on.
    /// </summary>
    internal void WaitForRoom()
    {
        if (!DispatcherQueue.HasThreadAccess) _output.WaitForRoom();
    }

    public void Reset(string? notice = null)
    {
        if (IsClosed) return;
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => Reset(notice));
            return;
        }

        _output.Clear();
        _screenCopy.Cancel();
        InvalidatePaste(); // A paste still reading the clipboard belongs to the old shell.
        _resetPending = true;
        _resetText = notice;
        SendNextWrite();
    }

    public void ApplyCurrentSettings()
    {
        if (IsClosed) return;
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(ApplyCurrentSettings);
            return;
        }

        var settings = SettingsService.Current;
        var preset = TerminalThemeCatalog.Resolve(settings.TerminalTheme, settings.Theme);
        // The web view shows this color until the page is ready. Its default is white in every theme.
        var background = Convert.ToInt32(preset.Palette.Background[1..], 16);
        _webView.DefaultBackgroundColor = Windows.UI.Color.FromArgb(
            255, (byte)(background >> 16), (byte)(background >> 8), (byte)background);
        _pendingOptions = new TerminalBridgeMessage
        {
            Type = "options",
            FontFamily = BuildFontFamily(settings.TerminalFontFamily),
            FontSize = Math.Clamp(settings.TerminalFontSize, 8, 32),
            CursorStyle = NormalizeCursorStyle(settings.TerminalCursorStyle),
            CursorBlink = settings.TerminalCursorBlink,
            ContrastCorrection = settings.TerminalContrastCorrection,
            BackspaceControlH = settings.TerminalBackspaceSendsControlH,
            HomeEndTilde = settings.TerminalHomeEndSendsTilde,
            PaneNavigation = _paneNavigation,
            WindowsPtyBuild = UsesConPty ? Environment.OSVersion.Version.Build : 0,
            SplitPaneShortcut = settings.SplitPaneShortcut,
            SplitPaneDownShortcut = settings.SplitPaneDownShortcut,
            MergePaneShortcut = settings.MergePaneShortcut,
            Scrollback = Math.Clamp(settings.TerminalScrollbackLines, 100, 50_000),
            ScreenReaderMode = settings.TerminalScreenReaderMode,
            Language = settings.Language,
            Theme = preset.Palette,
        };
        ApplyLoadingTheme(settings, preset);

        if (_rendererReady)
            Post(_pendingOptions);
    }

    // A shell or WebView can finish opening after Alt+2 or Alt+5. Only an explicit request
    // (for example Ctrl+9) should move focus out of Hosts or the chat question then.
    internal void FocusOnReady()
    {
        if (IsClosed || !AllowsFocus || XamlRoot is not { } root) return;
        for (var element = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as DependencyObject;
             element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is HostListPanel { KeepsKeyboard: true } or ChatWorkspace) return;
        }
        FocusTerminal();
    }

    public void FocusTerminal()
    {
        if (IsClosed || !AllowsFocus) return;
        // Moving a focus that is already right would drop the keys typed meanwhile.
        if (!HasPageKeyboard())
        {
            Focus(FocusState.Programmatic);
            // The page only shows a focused, blinking cursor while the web view itself holds
            // keyboard focus. Focusing this wrapper alone leaves a steady outline cursor.
            _webView.Focus(FocusState.Programmatic);
        }
        if (_rendererReady)
            Post(new TerminalBridgeMessage { Type = "focus" });
        ConfirmKeyboardFocus(5);
    }

    // Also true while the page is still taking over: the timer checks that it did.
    private bool HasPageKeyboard() => XamlRoot is { } root &&
        ReferenceEquals(FocusManager.GetFocusedElement(root), _webView) &&
        (_keyboardFocusTimer is { IsRunning: true } || IsPageWindow(GetFocus()));

    private static bool IsPageWindow(IntPtr window)
    {
        var name = new char[32];
        var length = window == 0 ? 0 : GetClassName(window, name, name.Length);
        return name.AsSpan(0, length).StartsWith("Chrome_WidgetWin");
    }

    /// <summary>
    /// WinUI moves its focus here at once, but Windows hands the keyboard to the page a moment
    /// later. A character typed in between arrives at this control and never at the page (#172).
    /// Windows gives each key to one window, so a key taken here cannot also reach the page.
    /// Limited to a handover this control asked for, in the pane in use, while it still has the
    /// focus. The timer that confirms the handover also ends it. IsLoaded is not a condition: the
    /// first key can arrive before WinUI dispatches Loaded.
    /// </summary>
    private void Control_CharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs args)
    {
        if (IsClosed || _failed || !_rendererReady || !AllowsFocus ||
            _keyboardFocusTimer is not { IsRunning: true } || XamlRoot is not { } root ||
            FocusManager.GetFocusedElement(root) is not { } focused ||
            !(ReferenceEquals(focused, _webView) || ReferenceEquals(focused, this)))
        {
            _handoffInput.Reset();
            return;
        }
        args.Handled = true;
        if (_handoffInput.Take(args.Character, IsDown(Windows.System.VirtualKey.Control),
                IsDown(Windows.System.VirtualKey.Menu), IsDown(Windows.System.VirtualKey.Shift),
                _pendingOptions?.BackspaceControlH == true) is { } text)
            ReceiveUserInput(text);

        static bool IsDown(Windows.System.VirtualKey key) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
    }

    private void ReceiveUserInput(string text)
    {
        UserInputReceived?.Invoke(this, EventArgs.Empty);
        SendText(text);
    }

    // A character the remote encoding cannot write is not replaced by another one: a command
    // with a different character in it is a different command. Nothing is sent instead.
    private void SendText(string text)
    {
        if (InputEncoding is not { } encoding)
            InputReceived?.Invoke(this, Encoding.UTF8.GetBytes(text));
        else if (encoding.TryEncode(text, out var bytes))
            InputReceived?.Invoke(this, bytes);
        else
            InputNotRepresentable?.Invoke(this, encoding.Name);
    }

    // A web view that was hidden, for example behind Settings, refuses the keyboard until it is
    // shown again a moment later. WinUI still reports it as focused, so every key would be lost
    // until a click. Look at the window that really has the keyboard and ask again.
    private void ConfirmKeyboardFocus(int attempts)
    {
        _keyboardFocusTimer?.Stop();
        var timer = _keyboardFocusTimer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(50);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            _handoffInput.Reset();
            if (IsClosed || !AllowsFocus || XamlRoot is not { } root ||
                !ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root), _webView))
                return;
            var window = GetFocus();
            if (window == 0) return; // Another application is active.
            if (IsPageWindow(window)) return;
            Focus(FocusState.Programmatic);
            _webView.Focus(FocusState.Programmatic);
            if (attempts > 1) ConfirmKeyboardFocus(attempts - 1);
        };
        timer.Start();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [System.Runtime.InteropServices.DllImport("user32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassName(
        IntPtr window, [System.Runtime.InteropServices.Out] char[] name, int capacity);

    /// <summary>
    /// Copy the text now on show in this terminal. Output still queued is not on screen
    /// yet, so the request does not wait for it.
    /// </summary>
    public void CopyVisibleScreen()
    {
        if (IsClosed) return;
        if (!_rendererReady || _failed)
        {
            _screenCopy.Cancel();
            ScreenCopyCompleted?.Invoke(this, ScreenCopyResult.Empty);
            return;
        }

        Post(new TerminalBridgeMessage { Type = "copyScreen", Id = _screenCopy.Request() });
    }

    private void TerminalRendererControl_Unloaded(object sender, RoutedEventArgs e)
    {
        InvalidatePaste();
        _screenCopy.Cancel();
        // A tab that is not shown may start slowly, which is no fault of the renderer.
        // The start-up limit only runs while the control is shown and starts over on return.
        StopStartupTimer();
    }

    private async void TerminalRendererControl_Loaded(object sender, RoutedEventArgs e)
    {
        if (IsClosed) return;
        // Also restarts the limit for a start-up that was interrupted by leaving the tab.
        if (!_failed)
            StartStartupTimer();
        if (_rendererReady)
        {
            FocusOnReady();
            return;
        }

        if (_initializing || _failed)
            return;

        _initializing = true;
        try
        {
            var assetFolder = Path.Combine(AppContext.BaseDirectory, "Assets", "Terminal");
            var entryPoint = Path.Combine(assetFolder, "index.html");
            if (!File.Exists(entryPoint))
                throw new FileNotFoundException("The packaged terminal renderer is missing.", entryPoint);

            // WebView2 otherwise creates a basename-dependent folder beside the apphost.
            var dataFolder = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "sutty", "WebView2");
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, dataFolder, null);
            if (IsClosed || _failed) return;
            await _webView.EnsureCoreWebView2Async(environment);
            if (IsClosed || _failed) return;
            var core = _webView.CoreWebView2 ??
                throw new InvalidOperationException("WebView2 initialization returned no CoreWebView2 instance.");

            core.Settings.IsScriptEnabled = true;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;

            core.NavigationStarting += Core_NavigationStarting;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.WebMessageReceived += Core_WebMessageReceived;
            core.ProcessFailed += Core_ProcessFailed;
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost,
                assetFolder,
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.Navigate($"https://{VirtualHost}/index.html");
        }
        catch (Exception error)
        {
            if (IsClosed) return;
            Fail(error.Message);
            Debug.WriteLine($"Terminal renderer initialization failed: {error}");
        }
        finally
        {
            _initializing = false;
        }
    }

    private void Core_ProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        // WebView2 restarts its GPU and helper processes by itself, for example after a display
        // driver update or sleep, and tells every terminal. The page and its text are still there.
        if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or
            CoreWebView2ProcessFailedKind.RenderProcessExited)
            Fail($"WebView2 process failed: {args.ProcessFailedKind}");
        else
            Debug.WriteLine($"WebView2 recovers from a failed process: {args.ProcessFailedKind}");
    }

    private static void Core_NavigationStarting(
        CoreWebView2 sender,
        CoreWebView2NavigationStartingEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, VirtualHost, StringComparison.OrdinalIgnoreCase))
        {
            args.Cancel = true;
        }
    }

    private async void Core_WebMessageReceived(
        CoreWebView2 sender,
        CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (IsClosed) return;
        try
        {
            var json = args.WebMessageAsJson;
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBridgeJsonCharacters)
                return;

            var message = JsonSerializer.Deserialize(
                json,
                TerminalBridgeJsonContext.Default.TerminalBridgeMessage);
            if (message is null || message.Version != ProtocolVersion)
                return;
            // A page that answers after start-up was given up stays given up.
            if (_failed)
                return;

            switch (message.Type)
            {
                case "ready":
                    _rendererReady = true;
                    _output.PageReady();
                    ApplyCurrentSettings();
                    // Before the first output, so the page sees the first prompt marker.
                    if (_autosuggest is not null) Post(_autosuggest);
                    SendNextWrite();
                    RendererReady?.Invoke(this, EventArgs.Empty);
                    FocusOnReady();
                    break;

                case "optionsApplied":
                    // The page now paints the selected theme, so the terminal can be shown.
                    _started = true;
                    CaptureAvailabilityChanged?.Invoke();
                    StopStartupTimer();
                    RemoveLoadingLogo();
                    break;

                case "writeComplete":
                    if (message.Id != 0 && message.Id == _inFlightId)
                    {
                        _inFlightId = 0;
                        _output.Confirm();
                        SendNextWrite();
                    }
                    break;

                case "moveEnd":
                    if (message.Id == _moveTarget?.Id) _moveTarget = null;
                    break;

                case "moveKey":
                    if (message.Data is { Length: > 0 and <= TerminalPaste.MaxInputLength } &&
                        _moveTarget?.Resolve(message.Id) is { IsClosed: false, IsLoaded: true, _failed: false } target)
                        target.ReceiveUserInput(message.Data);
                    break;

                case "input":
                    if (message.Data is not { Length: > 0 and <= TerminalPaste.MaxInputLength }) break;
                    if (message.User) ReceiveUserInput(message.Data);
                    else SendText(message.Data);
                    break;

                case "commandSucceeded":
                    // One short printable line. The store checks it again before writing.
                    if (message.Text is { Length: >= 3 and <= 200 } succeeded &&
                        !succeeded.AsSpan().ContainsAnyExceptInRange(' ', '~'))
                        CommandSucceeded?.Invoke(this, succeeded);
                    break;

                case "binaryInput":
                    // Legacy xterm mouse coordinates are bytes, including values above 127.
                    if (message.Data is { Length: > 0 and <= 64 } && !message.Data.AsSpan().ContainsAnyExceptInRange('\0', '\xff'))
                        InputReceived?.Invoke(this, Encoding.Latin1.GetBytes(message.Data));
                    break;

                case "resize":
                    if (message.Columns is >= 20 and <= 500 && message.Rows is >= 5 and <= 200)
                    {
                        ViewportSize = new TerminalSize(
                            (uint)message.Columns,
                            (uint)message.Rows,
                            (uint)Math.Clamp(message.PixelWidth, 0, 32_768),
                            (uint)Math.Clamp(message.PixelHeight, 0, 32_768));
                        TerminalSizeChanged?.Invoke(this, ViewportSize);
                    }
                    break;

                case "copy":
                    // Tell this terminal only after the clipboard really holds the text.
                    if (IsLoaded && message.Id > 0 &&
                        message.Text is { Length: > 0 and <= 4 * 1024 * 1024 })
                    {
                        if (await _screenCopy.CopyAsync(message.Text,
                                static (text, token) => ClipboardHelper.CopyTextAsync(text, cancellationToken: token))
                            == ScreenCopyResult.Copied)
                            Post(new TerminalBridgeMessage { Type = "copied", Id = message.Id });
                    }
                    break;

                case "recordingStopped":
                    RecordingStopped?.Invoke(this, EventArgs.Empty);
                    break;

                case "outputCopyStart":
                    _screenCopy.Start(message.Id);
                    break;

                case "outputCopyChunk":
                    _screenCopy.Append(message.Id, message.Text);
                    break;

                case "outputCopyEnd":
                case "outputCopyUnavailable":
                    var result = await _screenCopy.FinishAsync(message.Id, message.Type == "outputCopyUnavailable",
                        static (text, token) => ClipboardHelper.CopyTextAsync(text, cancellationToken: token));
                    if (result is { } completed && !IsClosed) ScreenCopyCompleted?.Invoke(this, completed);
                    break;

                case "pasteRequest":
                    if (!IsLoaded) break;
                    // Only a pointer can select another pane. A stale move must never fall back
                    // to the WebView that still had keyboard focus.
                    var pasteTarget = message.Id == 0 ? this : _moveTarget?.Resolve(message.Id);
                    if (pasteTarget is not { IsClosed: false, IsLoaded: true, _failed: false }) break;
                    if (message.Action == "pointer" && message.Id == 0)
                        PasteRequested?.Invoke(this, EventArgs.Empty);
                    await pasteTarget.RequestPasteAsync();
                    break;

                case "pasteTooLarge":
                    ShowPasteLimit();
                    break;

                case "appShortcut":
                    var shortcut = message.Action switch
                    {
                        "navigate" when message.Number is >= 1 and <= 9 =>
                            new TerminalAppShortcutRequest(
                                TerminalAppShortcutAction.Navigate,
                                message.Number),
                        "selectTab" when message.Number is >= 1 and <= 9 =>
                            new TerminalAppShortcutRequest(
                                TerminalAppShortcutAction.SelectTab,
                                message.Number),
                        "newTab" => new TerminalAppShortcutRequest(
                            TerminalAppShortcutAction.NewTab),
                        "settings" => new TerminalAppShortcutRequest(
                            TerminalAppShortcutAction.Settings),
                        "splitPane" => new TerminalAppShortcutRequest(
                            TerminalAppShortcutAction.SplitPane),
                        "splitPaneDown" => new TerminalAppShortcutRequest(
                            TerminalAppShortcutAction.SplitPaneDown),
                        "focusLeft" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.FocusLeft),
                        "focusRight" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.FocusRight),
                        "focusUp" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.FocusUp),
                        "focusDown" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.FocusDown),
                        "mergePane" => new TerminalAppShortcutRequest(
                            TerminalAppShortcutAction.MergePane),
                        "newSsh" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.NewSshConnection),
                        "closeTab" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.CloseTab),
                        "reconnect" => new TerminalAppShortcutRequest(TerminalAppShortcutAction.Reconnect),
                        _ => (TerminalAppShortcutRequest?)null,
                    };
                    if (shortcut is { } request)
                    {
                        if (request.Action is >= TerminalAppShortcutAction.FocusLeft and <= TerminalAppShortcutAction.FocusDown)
                            _moveId = message.Id;
                        AppShortcutRequested?.Invoke(this, request);
                    }
                    break;

                case "title":
                    if (message.Text is { Length: <= 256 })
                    {
                        TitlePathChanged?.Invoke(this, TerminalPathText.ReceivedPath(message.Directory));
                        if (TerminalPathText.ReceivedHost(message.Host) is { Length: > 0 } host)
                            TitleHostReceived?.Invoke(this, host);
                    }
                    break;

                case "error":
                    if (string.IsNullOrWhiteSpace(message.Text))
                        break;
                    var text = message.Text[..Math.Min(message.Text.Length, 2048)];
                    // Before the first theme is applied nothing can be shown, so the error
                    // ends start-up. Later errors are reported and the terminal keeps running.
                    if (_started)
                        RendererFailed?.Invoke(this, text);
                    else
                        Fail(text);
                    break;
            }
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Rejected terminal bridge message: {error}");
        }
    }

    private void SendNextWrite()
    {
        if (!_rendererReady || _failed || IsClosed || _inFlightId != 0)
            return;

        var data = _output.Take(out var dropped);
        if (dropped > 0)
        {
            _screenCopy.Cancel();
            _resetPending = true;
            _resetText = Loc.T(
                $"\r\n[sutty: 터미널 화면이 응답하지 않아 출력 {dropped:N0}바이트를 버리고 화면을 재설정했습니다.]\r\n",
                $"\r\n[sutty: the terminal view did not respond; dropped {dropped:N0} bytes of output and reset the screen.]\r\n");
        }
        if (_resetPending)
        {
            Post(new TerminalBridgeMessage { Type = "reset", Text = _resetText });
            _resetPending = false;
            _resetText = null;
        }

        if (data is null)
            return;

        _inFlightId = ++_nextWriteId;
        Post(new TerminalBridgeMessage
        {
            Type = "write",
            Id = _inFlightId,
            Data = Convert.ToBase64String(data),
        });
    }

    private void Post(TerminalBridgeMessage message)
    {
        if (IsClosed || _failed || _webView.CoreWebView2 is null)
            return;

        message.Version = ProtocolVersion;
        var json = JsonSerializer.Serialize(
            message,
            TerminalBridgeJsonContext.Default.TerminalBridgeMessage);
        _webView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private void Fail(string message)
    {
        if (_failed || IsClosed)
            return;

        _failed = true;
        _rendererReady = false;
        StopStartupTimer();
        RemoveLoadingLogo();
        _screenCopy.Cancel();
        _output.Close();
        CaptureAvailabilityChanged?.Invoke();
        RendererFailed?.Invoke(this, message);
    }

    private void StartStartupTimer()
    {
        if (_started || _startupTimer is not null)
            return;

        _startupTimer = DispatcherQueue.CreateTimer();
        _startupTimer.Interval = StartupTimeout;
        _startupTimer.IsRepeating = false;
        _startupTimer.Tick += StartupTimer_Tick;
        _startupTimer.Start();
    }

    private void StopStartupTimer()
    {
        if (_startupTimer is not { } timer)
            return;

        _startupTimer = null;
        timer.Tick -= StartupTimer_Tick;
        timer.Stop();
    }

    private void StartupTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        // A tick queued just before the timer was stopped belongs to no start-up.
        if (!ReferenceEquals(sender, _startupTimer))
            return;

        StopStartupTimer();
        if (_started)
            return;

        Fail(Loc.T(
            "터미널 화면을 준비하지 못했습니다. 탭을 닫고 다시 열어 주세요.",
            "The terminal view did not start. Close the tab and open it again."));
    }

    /// <summary>
    /// Cover the web view with the terminal background and a softly pulsing Sutty logo
    /// until the packaged page has applied its first theme. There is no minimum display time.
    /// </summary>
    private void ShowLoadingLogo()
    {
        var logo = new Microsoft.UI.Xaml.Shapes.Path
        {
            Width = 72,
            Height = 72,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // The shared vector path of Assets/sutty.svg. Its colors come from ApplyLoadingTheme.
        if (Application.Current.Resources.TryGetValue("AppLogo", out var style) && style is Style logoStyle)
            logo.Style = logoStyle;

        _loadingOverlay = new Border
        {
            IsHitTestVisible = false,
            Child = logo,
        };
        var settings = SettingsService.Current;
        ApplyLoadingTheme(settings, TerminalThemeCatalog.Resolve(settings.TerminalTheme, settings.Theme));
        AutomationProperties.SetAccessibilityView(
            _loadingOverlay, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        _root.Children.Add(_loadingOverlay);

        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            return;

        var fade = new DoubleAnimation
        {
            From = 1,
            To = 0.35,
            Duration = new Duration(TimeSpan.FromMilliseconds(900)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(fade, logo);
        Storyboard.SetTargetProperty(fade, "Opacity");
        _loadingPulse = new Storyboard();
        _loadingPulse.Children.Add(fade);
        logo.Loaded += LoadingLogo_Loaded;
    }

    private void LoadingLogo_Loaded(object sender, RoutedEventArgs e) => _loadingPulse?.Begin();

    private void RemoveLoadingLogo()
    {
        if (_loadingOverlay is not { } overlay)
            return;

        _loadingOverlay = null;
        if (overlay.Child is FrameworkElement logo)
            logo.Loaded -= LoadingLogo_Loaded;
        _loadingPulse?.Stop();
        _loadingPulse = null;
        _root.Children.Remove(overlay);
    }

    /// <summary>
    /// Paint the terminal area in the terminal's own theme from the first frame: the control,
    /// the web view's default background, and the loading screen with that theme's logo gradient. A terminal theme chosen separately from the application theme therefore
    /// gets a matching logo, and a theme change while loading is followed.
    /// </summary>
    private void ApplyLoadingTheme(AppSettings settings, TerminalThemePreset preset)
    {
        // The web view otherwise paints white until its page has loaded, and again while a
        // tab is being shown. Keep its own background on the terminal color as well.
        var background = ParseColor(preset.Palette.Background, 0x0A0D10);
        Background = new SolidColorBrush(background);
        _webView.DefaultBackgroundColor = background;
        if (_loadingOverlay is not { } overlay)
            return;

        overlay.Background = new SolidColorBrush(background);
        if (overlay.Child is not Microsoft.UI.Xaml.Shapes.Path logo)
            return;

        var colors = ThemeManager.Find(
            ThemeCatalog.ResolveTerminal(settings.TerminalTheme, settings.Theme).Name).Colors;
        var gradient = new LinearGradientBrush
        {
            // Same direction as the gradient in Assets/sutty.svg.
            StartPoint = new Windows.Foundation.Point(0.08, 1),
            EndPoint = new Windows.Foundation.Point(0.92, 0),
        };
        gradient.GradientStops.Add(new GradientStop
        {
            Offset = 0,
            Color = ParseColor(colors.GetValueOrDefault("GradientStart"), 0x2E7CD6),
        });
        gradient.GradientStops.Add(new GradientStop
        {
            Offset = 1,
            Color = ParseColor(colors.GetValueOrDefault("GradientEnd"), 0x14A79C),
        });
        logo.Fill = gradient;
    }

    private static Windows.UI.Color ParseColor(string? hex, uint fallback)
    {
        var value = hex is { Length: 7 } && hex[0] == '#' &&
            uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb)
            ? rgb
            : fallback;
        return Windows.UI.Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static string BuildFontFamily(string? fontFamily)
    {
        var primary = string.IsNullOrWhiteSpace(fontFamily)
            ? "Cascadia Mono"
            : fontFamily.Trim()[..Math.Min(fontFamily.Trim().Length, 128)];
        return $"'{primary.Replace("'", string.Empty)}', 'Cascadia Mono', Consolas, monospace";
    }

    private static string NormalizeCursorStyle(string? cursorStyle) =>
        cursorStyle?.ToLowerInvariant() switch
        {
            "block" => "block",
            "underline" => "underline",
            _ => "bar",
        };
}
