using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using sutty.Core.Terminal;
using sutty.Setting;
using sutty.UI.Helpers;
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
    private const int MaxQueuedOutputBytes = 4 * 1024 * 1024;
    private const int MaxBridgeJsonCharacters = 6 * 1024 * 1024;
    private const string VirtualHost = "sutty-terminal.local";

    /// <summary>
    /// What the copy-output button puts on the clipboard when there is no output to copy
    /// yet, for example right after connecting. It is only copied, never typed or run.
    /// </summary>
    internal const string DefaultOutputCopyText = "echo \"hello world\"";

    private readonly WebView2 _webView = new();
    private readonly Queue<byte[]> _pendingWrites = [];
    private int _queuedOutputBytes;
    private int _inFlightBytes;
    private long _inFlightId;
    private long _nextWriteId;
    private long _droppedOutputBytes;
    private bool _resetPending;
    private string? _resetText;
    private bool _rendererReady;
    private bool _initializing;
    private bool _failed;
    private TerminalBridgeMessage? _pendingOptions;
    private bool _copyLatestOutputPending;
    private int _copyWritesRemaining;
    private long _outputCopyId;
    private StringBuilder? _outputCopy;
    private CancellationTokenSource? _outputCopyCancellation;
    private bool _pastePending;
    private long _pasteGeneration;
    private int _closed;

    private bool IsClosed => Volatile.Read(ref _closed) != 0;

    public TerminalRendererControl()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = true;
        Content = _webView;
        Loaded += TerminalRendererControl_Loaded;
        ActualThemeChanged += TerminalRendererControl_ActualThemeChanged;
    }

    public event EventHandler<byte[]>? InputReceived;
    public event EventHandler<TerminalSize>? TerminalSizeChanged;
    public event EventHandler<string>? TitleChanged;
    public event EventHandler<TerminalAppShortcutRequest>? AppShortcutRequested;
    public event EventHandler? RendererReady;
    public event EventHandler<string>? RendererFailed;
    public event EventHandler<bool>? OutputCopyCompleted;
    public event EventHandler? RecordingStopped;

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

    // Capture only the active xterm viewport, never the desktop or scrollback.
    internal async Task<byte[]> CapturePngAsync(CancellationToken token)
    {
        if (IsClosed || !_rendererReady || _failed || !_webView.IsLoaded ||
            _webView.ActualWidth <= 0 || _webView.ActualHeight <= 0)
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
    public string? OutputShell { get; set; }
    public TerminalSize ViewportSize { get; private set; } = new(120, 40);

    /// <summary>Release this tab's renderer. Navigation and Unloaded do not close it.</summary>
    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        Loaded -= TerminalRendererControl_Loaded;
        ActualThemeChanged -= TerminalRendererControl_ActualThemeChanged;
        _rendererReady = false;
        CancelOutputCopy();
        _pendingWrites.Clear();
        _queuedOutputBytes = 0;
        _inFlightId = 0;
        _inFlightBytes = 0;
        _pendingOptions = null;
        _resetPending = false;
        _resetText = null;
        InputReceived = null;
        TerminalSizeChanged = null;
        TitleChanged = null;
        AppShortcutRequested = null;
        RendererReady = null;
        RendererFailed = null;
        OutputCopyCompleted = null;
        RecordingStopped = null;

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

    public void Write(ReadOnlyMemory<byte> data)
    {
        if (data.IsEmpty || _failed || IsClosed)
            return;

        var copy = data.ToArray();
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => QueueWrite(copy));
            return;
        }

        QueueWrite(copy);
    }

    public void Reset(string? notice = null)
    {
        if (IsClosed) return;
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => Reset(notice));
            return;
        }

        _pendingWrites.Clear();
        _queuedOutputBytes = 0;
        CancelOutputCopy();
        ++_pasteGeneration; // A paste still reading the clipboard belongs to the old shell.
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
        _pendingOptions = new TerminalBridgeMessage
        {
            Type = "options",
            FontFamily = BuildFontFamily(settings.TerminalFontFamily),
            FontSize = Math.Clamp(settings.TerminalFontSize, 8, 32),
            CursorStyle = NormalizeCursorStyle(settings.TerminalCursorStyle),
            CursorBlink = settings.TerminalCursorBlink,
            BackspaceControlH = settings.TerminalBackspaceSendsControlH,
            HomeEndTilde = settings.TerminalHomeEndSendsTilde,
            Scrollback = Math.Clamp(settings.TerminalScrollbackLines, 100, 50_000),
            ScreenReaderMode = settings.TerminalScreenReaderMode,
            Language = settings.Language,
            OutputShell = OutputShell,
            Theme = preset.Palette,
        };

        if (_rendererReady)
            Post(_pendingOptions);
    }

    public void FocusTerminal()
    {
        if (IsClosed) return;
        Focus(FocusState.Programmatic);
        // The page only shows a focused, blinking cursor while the web view itself holds
        // keyboard focus. Focusing this wrapper alone leaves a steady outline cursor.
        _webView.Focus(FocusState.Programmatic);
        if (_rendererReady)
            Post(new TerminalBridgeMessage { Type = "focus" });
    }

    /// <summary>Copy the entire latest rendered command output after pending PTY writes.</summary>
    public void CopyLatestOutput()
    {
        if (IsClosed) return;
        if (!_rendererReady || _failed)
        {
            _ = CopyDefaultOutputAsync(++_outputCopyId);
            return;
        }

        _outputCopyCancellation?.Cancel();
        _outputCopyCancellation = null;
        _copyLatestOutputPending = true;
        _copyWritesRemaining = _pendingWrites.Count + (_inFlightId == 0 ? 0 : 1);
        SendNextWrite();
    }

    private async Task CopyDefaultOutputAsync(long copyId)
    {
        _outputCopy = null;
        _outputCopyCancellation?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _outputCopyCancellation = cancellation;
        try
        {
            var copied = await ClipboardHelper.CopyTextAsync(
                DefaultOutputCopyText, allowEmpty: false, cancellation.Token);
            if (!IsClosed && copyId == _outputCopyId)
                OutputCopyCompleted?.Invoke(this, copied);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_outputCopyCancellation, cancellation))
                _outputCopyCancellation = null;
        }
    }

    private void CancelOutputCopy()
    {
        ++_outputCopyId; // Reject late clipboard chunks from a previous terminal generation.
        var pending = _copyLatestOutputPending || _outputCopy is not null || _outputCopyCancellation is not null;
        _outputCopyCancellation?.Cancel();
        _outputCopyCancellation = null;
        _outputCopy = null;
        _copyLatestOutputPending = false;
        _copyWritesRemaining = 0;
        if (pending && !IsClosed) OutputCopyCompleted?.Invoke(this, false);
    }

    public void FindNext(string? text = null)
    {
        if (_rendererReady && !IsClosed)
            Post(new TerminalBridgeMessage { Type = "findNext", Text = text });
    }

    public void FindPrevious(string? text = null)
    {
        if (_rendererReady && !IsClosed)
            Post(new TerminalBridgeMessage { Type = "findPrevious", Text = text });
    }

    private async void TerminalRendererControl_Loaded(object sender, RoutedEventArgs e)
    {
        if (IsClosed) return;
        if (_rendererReady)
        {
            FocusTerminal();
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
            if (IsClosed) return;
            await _webView.EnsureCoreWebView2Async(environment);
            if (IsClosed) return;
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

    private void Core_ProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args) =>
        Fail($"WebView2 process failed: {args.ProcessFailedKind}");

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

            switch (message.Type)
            {
                case "ready":
                    _rendererReady = true;
                    ApplyCurrentSettings();
                    SendNextWrite();
                    RendererReady?.Invoke(this, EventArgs.Empty);
                    FocusTerminal();
                    break;

                case "writeComplete":
                    if (message.Id != 0 && message.Id == _inFlightId)
                    {
                        _inFlightId = 0;
                        _inFlightBytes = 0;
                        if (_copyLatestOutputPending && _copyWritesRemaining > 0)
                            --_copyWritesRemaining;
                        SendNextWrite();
                    }
                    break;

                case "input":
                    if (message.Data is { Length: > 0 and <= 4 * 1024 * 1024 })
                        InputReceived?.Invoke(this, Encoding.UTF8.GetBytes(message.Data));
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
                    if (message.Text is { Length: > 0 and <= 4 * 1024 * 1024 } &&
                        ClipboardHelper.CopyText(message.Text) && message.Id > 0)
                    {
                        Post(new TerminalBridgeMessage { Type = "copied", Id = message.Id });
                    }
                    break;

                case "recordingStopped":
                    RecordingStopped?.Invoke(this, EventArgs.Empty);
                    break;

                case "outputCopyStart":
                    if (message.Id == _outputCopyId)
                        _outputCopy = new StringBuilder();
                    break;

                case "outputCopyChunk":
                    if (message.Id == _outputCopyId && _outputCopy is not null &&
                        message.Text is { Length: <= 256 * 1024 })
                    {
                        _outputCopy.Append(message.Text);
                    }
                    break;

                case "outputCopyEnd":
                    if (message.Id == _outputCopyId && _outputCopy is not null)
                    {
                        var textToCopy = _outputCopy.ToString();
                        _outputCopy = null;
                        _outputCopyCancellation?.Cancel();
                        using var cancellation = new CancellationTokenSource();
                        _outputCopyCancellation = cancellation;
                        try
                        {
                            var copied = await ClipboardHelper.CopyTextAsync(
                                textToCopy, allowEmpty: true, cancellation.Token);
                            if (!IsClosed && message.Id == _outputCopyId)
                                OutputCopyCompleted?.Invoke(this, copied);
                        }
                        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                        finally
                        {
                            if (ReferenceEquals(_outputCopyCancellation, cancellation))
                                _outputCopyCancellation = null;
                        }
                    }
                    break;

                case "outputCopyUnavailable":
                    if (message.Id == _outputCopyId)
                        await CopyDefaultOutputAsync(message.Id);
                    break;

                case "pasteRequest":
                    // One paste at a time. The clipboard read is asynchronous: drop the text
                    // if this terminal was reset or reconnected, closed, or left the screen
                    // (another tab was selected) before it arrived.
                    if (_pastePending) break;
                    _pastePending = true;
                    var pasteGeneration = _pasteGeneration;
                    string? text;
                    try { text = await ClipboardHelper.GetTextAsync(); }
                    finally { _pastePending = false; }
                    if (!IsClosed && IsLoaded && pasteGeneration == _pasteGeneration &&
                        !string.IsNullOrEmpty(text) && text.Length <= 4 * 1024 * 1024)
                    {
                        Post(new TerminalBridgeMessage { Type = "paste", Text = text });
                    }
                    break;

                case "appShortcut":
                    var shortcut = message.Action switch
                    {
                        "navigate" when message.Number is >= 1 and <= 8 =>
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
                        _ => (TerminalAppShortcutRequest?)null,
                    };
                    if (shortcut is { } request)
                        AppShortcutRequested?.Invoke(this, request);
                    break;

                case "title":
                    if (message.Text is { Length: <= 256 })
                        TitleChanged?.Invoke(this, message.Text);
                    break;

                case "error":
                    if (!string.IsNullOrWhiteSpace(message.Text))
                        RendererFailed?.Invoke(this, message.Text[..Math.Min(message.Text.Length, 2048)]);
                    break;
            }
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Rejected terminal bridge message: {error}");
        }
    }

    private void QueueWrite(byte[] data)
    {
        if (_failed || IsClosed || data.Length == 0)
            return;

        if (data.Length > MaxQueuedOutputBytes)
        {
            _droppedOutputBytes += _queuedOutputBytes + data.LongLength;
            _pendingWrites.Clear();
            _queuedOutputBytes = 0;
            RequestOverflowReset();
            return;
        }

        if (_queuedOutputBytes + _inFlightBytes + data.Length > MaxQueuedOutputBytes)
        {
            _droppedOutputBytes += _queuedOutputBytes;
            _pendingWrites.Clear();
            _queuedOutputBytes = 0;
            RequestOverflowReset();
        }

        _pendingWrites.Enqueue(data);
        _queuedOutputBytes += data.Length;
        SendNextWrite();
    }

    private void RequestOverflowReset()
    {
        CancelOutputCopy();
        _resetPending = true;
        _resetText = Loc.T(
            $"\r\n[sutty: 터미널 출력 대기열 한도를 초과하여 {_droppedOutputBytes:N0}바이트를 버리고 화면을 재설정했습니다.]\r\n",
            $"\r\n[sutty: terminal output exceeded the bounded queue; dropped {_droppedOutputBytes:N0} bytes and reset the screen.]\r\n");
    }

    private void SendNextWrite()
    {
        if (!_rendererReady || _failed || IsClosed || _inFlightId != 0)
            return;

        if (_resetPending)
        {
            Post(new TerminalBridgeMessage { Type = "reset", Text = _resetText });
            _resetPending = false;
            _resetText = null;
            _droppedOutputBytes = 0;
        }

        // Fence the request at the writes present when clicked. A continuously
        // running program must not postpone copying until its output queue is empty.
        if (_copyLatestOutputPending && _copyWritesRemaining == 0)
        {
            _copyLatestOutputPending = false;
            _outputCopy = null;
            Post(new TerminalBridgeMessage { Type = "copyLatestOutput", Id = ++_outputCopyId });
        }

        if (!_pendingWrites.TryDequeue(out var data))
            return;

        _queuedOutputBytes -= data.Length;
        _inFlightBytes = data.Length;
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
        CancelOutputCopy();
        _pendingWrites.Clear();
        _queuedOutputBytes = 0;
        RendererFailed?.Invoke(this, message);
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
