using System;
using System.Threading.Tasks;

namespace sutty.UI.Helpers;

/// <summary>Decides when a terminal paste is long enough to ask about first.</summary>
internal static class LongPaste
{
    /// <summary>
    /// Lines the terminal would receive. CRLF, CR and LF each end one line, and the line
    /// break that ends a copied last line does not start another.
    /// </summary>
    public static int CountLines(string text)
    {
        if (text.Length == 0) return 0;
        var lines = 1;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
            else if (text[index] is not ('\r' or '\n')) continue;
            if (index + 1 < text.Length) lines++;
        }
        return lines;
    }

    /// <summary>
    /// The whole pasted text for display. Only control characters that a text box would
    /// hide or stop at are replaced, one for one, by their visible symbols.
    /// </summary>
    public static string PreviewText(string text) => string.Create(text.Length, text, (view, source) =>
    {
        for (var index = 0; index < view.Length; index++)
            view[index] = source[index] switch
            {
                '\t' or '\r' or '\n' => source[index],
                < ' ' => (char)('\u2400' + source[index]),
                '\u007f' => '\u2421',
                _ => source[index],
            };
    });

    /// <summary>Either limit is enough: many short lines, or one very long line.</summary>
    public static bool NeedsConfirmation(string text, bool enabled, int lineLimit, int characterLimit) =>
        enabled && (text.Length >= characterLimit || CountLines(text) >= lineLimit);
}

// Owned by one renderer and accessed on its UI thread.
internal sealed class TerminalPaste
{
    // UTF-16 units. xterm may enable bracketed paste during the confirmation.
    internal const int MaxTextLength = 4 * 1024 * 1024;
    internal const int MaxInputLength = MaxTextLength + 12; // ESC[200~ and ESC[201~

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

    /// <summary>
    /// Reads, optionally asks, then sends once. A tab switch, reset or close while reading
    /// or asking discards the paste, even if the answer was yes.
    /// </summary>
    public async Task RequestAsync(
        Func<Task<string?>> read, Action<string> send, Func<string, Task<bool>>? confirm = null,
        Action? tooLarge = null)
    {
        if (!_active || _pending) return;
        var generation = _generation;
        _pending = true;
        try
        {
            var text = await read();
            if (generation != _generation || string.IsNullOrEmpty(text)) return;
            if (text.Length > MaxTextLength)
            {
                tooLarge?.Invoke();
                return;
            }
            if (confirm is not null && (!await confirm(text) || generation != _generation))
                return;
            send(text);
        }
        finally
        {
            // A newer request can already be reading after a tab switch or reset.
            if (generation == _generation) _pending = false;
        }
    }
}
