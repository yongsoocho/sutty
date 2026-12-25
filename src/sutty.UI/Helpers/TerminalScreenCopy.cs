using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Helpers;

internal enum ScreenCopyResult { Copied, Empty, Failed }

// One UI-thread request per renderer, from the first bridge chunk through clipboard retries.
internal sealed class TerminalScreenCopy
{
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

    public long Request()
    {
        Cancel();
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
