using System;
using System.Threading.Tasks;

namespace sutty.UI.Helpers;

// Owned by one renderer and accessed on its UI thread.
internal sealed class TerminalPaste
{
    private long _generation;
    private bool _active;
    private bool _pending;

    public void SetActive(bool active)
    {
        _active = active;
        if (!active) Invalidate();
    }

    public void Invalidate()
    {
        ++_generation;
        _pending = false;
    }

    public async Task RequestAsync(Func<Task<string?>> read, Action<string> send)
    {
        if (!_active || _pending) return;
        var generation = _generation;
        _pending = true;
        try
        {
            var text = await read();
            if (generation == _generation && text is { Length: > 0 and <= 4 * 1024 * 1024 })
                send(text);
        }
        finally
        {
            // A newer request can already be reading after a tab switch or reset.
            if (generation == _generation) _pending = false;
        }
    }
}
