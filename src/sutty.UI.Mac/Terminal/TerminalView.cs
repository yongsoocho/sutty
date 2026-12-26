using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using Avalonia.Threading;
using sutty.Core.Terminal;
using sutty.Platform.Mac.WebKit;
using sutty.Setting;
using System.Text;
using System.Text.Json;

namespace sutty.UI.Mac.Terminal;

/// <summary>
/// The shared xterm.js page in a WKWebView, bound to one terminal for its whole life. Input can
/// therefore never reach another session.
/// </summary>
internal sealed class TerminalView : NativeControlHost, IDisposable
{
    private const int MaximumInputLength = 4 * 1024 * 1024 + 12; // The page's own limit.
    private const int MaximumMessageLength = 6 * MaximumInputLength + 1024; // \uXXXX and the envelope.
    private const int MaximumQueuedBytes = 1024 * 1024;
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(20);

    private readonly IInteractiveTerminal _terminal;
    private readonly MacWebView _page;
    private readonly DispatcherTimer _startup;
    private readonly CancellationTokenSource _closed = new();
    // Input keeps its order: each write starts after the one before it has finished.
    private Task _input = Task.CompletedTask;
    // Output waits here for the page. A full queue pauses the terminal's reader.
    private readonly Queue<byte[]> _output = new();
    private readonly object _outputGate = new();
    private int _queuedBytes;
    private long _writeId;
    private bool _writing;
    private TaskCompletionSource<string>? _screen;
    private readonly StringBuilder _screenText = new();
    private long _screenId;
    private bool _ready;
    private bool _disposed;

    public TerminalView(IInteractiveTerminal terminal)
    {
        _terminal = terminal;
        _page = new MacWebView(LoadPage(), LoadBridgeScript(), MaximumMessageLength);
        _page.MessageReceived += OnPageMessage;
        _page.Failed += Fail;
        _terminal.TerminalDataReceived += OnTerminalData;
        _startup = new DispatcherTimer { Interval = StartupLimit };
        _startup.Tick += (_, _) => Fail(MacText.T(
            "터미널 화면을 준비하지 못했습니다.", "The terminal view did not start."));
        _startup.Start();
        _page.Load("index.html");
    }

    /// <summary>The page has painted its theme and reported its size.</summary>
    public event Action<TerminalSize>? Started;
    public event Action<string>? Failed;

    public MacWebView Page => _page;
    public TerminalSize? ViewportSize { get; private set; }

    public void FocusTerminal()
    {
        if (_disposed) return;
        _page.Focus();
        Post(new BridgeMessage { Type = "focus" });
    }

    /// <summary>The text now on show, as the page sees it. Empty for a blank screen.</summary>
    public Task<string> ReadScreenAsync()
    {
        _screen?.TrySetResult("");
        _screen = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _screenText.Clear();
        Post(new BridgeMessage { Type = "copyScreen", Id = ++_screenId });
        return _screen.Task;
    }

    public void ShowSearch() => Post(new BridgeMessage { Type = "findNext" });

    public async Task CopySelectionAsync()
    {
        if (_disposed) return;
        var text = await _page.EvaluateTextAsync("window.suttyTranscript.selection()");
        // An empty selection leaves the clipboard alone.
        if (!string.IsNullOrEmpty(text) && Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    public async Task PasteAsync()
    {
        if (Clipboard is not { } clipboard) return;
        var text = await clipboard.TryGetTextAsync();
        // The page adds bracketed-paste markers and enforces the size limit.
        if (!string.IsNullOrEmpty(text) && !_disposed)
            Post(new BridgeMessage { Type = "paste", Text = text });
    }

    private IClipboard? Clipboard => TopLevel.GetTopLevel(this)?.Clipboard;

    // The page outlives the visual tree so that it can be hidden and shown again.
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) =>
        new PlatformHandle(_page.Handle, "NSView");

    protected override void DestroyNativeControlCore(IPlatformHandle control) { }

    private static Dictionary<string, byte[]> LoadPage()
    {
        // In the app bundle, data lives in Contents/Resources and code in Contents/MacOS.
        var bundled = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Terminal"));
        var folder = Directory.Exists(bundled) ? bundled : Path.Combine(AppContext.BaseDirectory, "Terminal");
        return Directory.EnumerateFiles(folder).ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
    }

    private static string LoadBridgeScript()
    {
        using var stream = typeof(TerminalView).Assembly.GetManifestResourceStream("terminal-bridge.js")
            ?? throw new InvalidOperationException("The terminal bridge is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void Post(BridgeMessage message)
    {
        if (!_disposed)
            _page.Execute($"suttyReceive({JsonSerializer.Serialize(message, BridgeJsonContext.Default.BridgeMessage)})");
    }

    private void OnPageMessage(string json)
    {
        BridgeMessage? message;
        try { message = JsonSerializer.Deserialize(json, BridgeJsonContext.Default.BridgeMessage); }
        catch (JsonException) { return; }
        if (_disposed || message is not { Version: 1 })
            return;

        switch (message.Type)
        {
            case "ready":
                _ready = true;
                Post(BridgeMessage.Options(SettingsService.Current));
                break;
            case "optionsApplied":
                _startup.Stop();
                _page.SetVisible(true);
                SendNextOutput();
                break;
            case "resize" when message is { Columns: >= 20 and <= 500, Rows: >= 5 and <= 200 }:
                OnPageResized(new TerminalSize((uint)message.Columns, (uint)message.Rows,
                    (uint)Math.Clamp(message.PixelWidth ?? 0, 0, 32_768),
                    (uint)Math.Clamp(message.PixelHeight ?? 0, 0, 32_768)));
                break;
            case "input" when message.Data is { Length: > 0 and <= MaximumInputLength } text:
                Send(Encoding.UTF8.GetBytes(text));
                break;
            case "binaryInput" when message.Data is { Length: > 0 and <= 64 } bytes && bytes.All(value => value <= 0xff):
                Send(Encoding.Latin1.GetBytes(bytes));
                break;
            case "writeComplete" when message.Id == _writeId:
                _writing = false;
                SendNextOutput();
                break;
            case "copy" when message.Text is { Length: > 0 } text:
                _ = AcknowledgeCopyAsync(text, message.Id);
                break;
            case "pasteRequest":
                _ = PasteAsync();
                break;
            case "outputCopyChunk" when message.Id == _screenId:
                _screenText.Append(message.Text);
                break;
            case "outputCopyEnd" or "outputCopyUnavailable" when message.Id == _screenId:
                _screen?.TrySetResult(_screenText.ToString());
                break;
            case "error" when !string.IsNullOrWhiteSpace(message.Text):
                Fail(message.Text[..Math.Min(message.Text.Length, 2048)]);
                break;
        }
    }

    private async Task AcknowledgeCopyAsync(string text, long? id)
    {
        if (Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(text);
        Post(new BridgeMessage { Type = "copied", Id = id });
    }

    private void OnPageResized(TerminalSize size)
    {
        var first = ViewportSize is null;
        ViewportSize = size;
        if (first)
            Started?.Invoke(size);
        else
            _ = _terminal.ResizeTerminalAsync(size);
    }

    private void Send(byte[] data) => _input = SendAfterAsync(_input, data);

    private async Task SendAfterAsync(Task previous, byte[] data)
    {
        await previous;
        try { await _terminal.SendTerminalInputAsync(data, _closed.Token); }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException or IOException)
        {
            // The shell ended first. Its state change already tells the user.
        }
    }

    private void OnTerminalData(object? sender, TerminalDataReceivedEventArgs args)
    {
        lock (_outputGate)
        {
            while (!_disposed && _queuedBytes >= MaximumQueuedBytes)
                Monitor.Wait(_outputGate);
            if (_disposed) return;
            _output.Enqueue(args.Data.ToArray());
            _queuedBytes += args.Data.Length;
        }
        Dispatcher.UIThread.Post(SendNextOutput);
    }

    private void SendNextOutput()
    {
        if (_disposed || !_ready || _writing) return;
        byte[] data;
        lock (_outputGate)
        {
            if (_output.Count == 0) return;
            data = _output.Count == 1 ? _output.Dequeue() : Combine();
            _queuedBytes -= data.Length;
            Monitor.PulseAll(_outputGate);
        }
        _writing = true;
        Post(new BridgeMessage { Type = "write", Id = ++_writeId, Data = Convert.ToBase64String(data) });
    }

    private byte[] Combine()
    {
        var data = new byte[_queuedBytes];
        var offset = 0;
        while (_output.TryDequeue(out var part))
        {
            part.CopyTo(data, offset);
            offset += part.Length;
        }
        return data;
    }

    private void Fail(string message)
    {
        _startup.Stop();
        Failed?.Invoke(message);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _startup.Stop();
        _terminal.TerminalDataReceived -= OnTerminalData;
        lock (_outputGate)
        {
            _disposed = true;
            _output.Clear();
            Monitor.PulseAll(_outputGate);
        }
        _screen?.TrySetResult("");
        _closed.Cancel();
        _closed.Dispose();
        _page.Dispose();
    }
}
