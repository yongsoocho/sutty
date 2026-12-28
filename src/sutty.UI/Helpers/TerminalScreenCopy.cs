using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Helpers;

internal enum ScreenCopyResult { Copied, Empty, Failed }

// One UI-thread request per renderer, from the first bridge chunk through clipboard retries.
internal sealed class TerminalScreenCopy
{
    // The clipboard is one for all tabs: only the newest copy of the window may still write to it.
    private static TerminalScreenCopy? _latest;

    private long _id;
    private bool _requested;
    private StringBuilder? _text;
    private CancellationTokenSource? _writing;

    public void Cancel()
    {
        ++_id;
        _requested = false;
        _text = null;
        _writing?.Cancel();
        _writing = null;
    }

    /// <summary>Drops the retries of an older copy, in any tab, because something newer is copied.</summary>
    public static void CancelPending()
    {
        _latest?.Cancel();
        _latest = null;
    }

    public long Request()
    {
        CancelPending();
        Cancel();
        _latest = this;
        _requested = true;
        return _id;
    }

    public void Start(long id)
    {
        if (_requested && id == _id) _text ??= new StringBuilder();
    }

    public void Append(long id, string? chunk)
    {
        if (id == _id && chunk is { Length: <= 256 * 1024 }) _text?.Append(chunk);
    }

    public async Task<ScreenCopyResult?> FinishAsync(long id, bool unavailable,
        Func<string, CancellationToken, Task<bool>> write)
    {
        if (!_requested || id != _id || (!unavailable && _text is null)) return null;
        _requested = false;
        var text = unavailable ? null : _text?.ToString();
        _text = null;
        if (string.IsNullOrWhiteSpace(text)) return ScreenCopyResult.Empty;
        return await WriteAsync(id, text, write);
    }

    /// <summary>
    /// Copies text that is already here, a selection. Null when Cancel or a newer copy in any tab
    /// ended it, so a late retry never replaces what the user copied since.
    /// </summary>
    public Task<ScreenCopyResult?> CopyAsync(string text, Func<string, CancellationToken, Task<bool>> write)
    {
        var id = Request();
        _requested = false;
        return WriteAsync(id, text, write);
    }

    private async Task<ScreenCopyResult?> WriteAsync(
        long id, string text, Func<string, CancellationToken, Task<bool>> write)
    {
        using var cancellation = new CancellationTokenSource();
        _writing = cancellation;
        try
        {
            var copied = await write(text, cancellation.Token);
            if (id != _id) return null;
            return copied ? ScreenCopyResult.Copied : ScreenCopyResult.Failed;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return null; }
        finally
        {
            if (id == _id) _writing = null;
        }
    }
}
