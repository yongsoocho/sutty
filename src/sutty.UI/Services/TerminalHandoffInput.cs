namespace sutty.UI.Services;

/// <summary>
/// Characters typed while a shell starts (#424) or its page takes the keyboard (#172). Only keys whose
/// bytes are certain are passed on, with the bytes the page itself would send. The character alone
/// cannot tell Ctrl+H from Backspace or Ctrl+Shift+C from Ctrl+C, so other keys are dropped, as
/// they were before.
/// </summary>
internal sealed class TerminalHandoffInput
{
    private char _highSurrogate;
    private object? _attempt;
    private System.Text.StringBuilder? _pending;
    private bool _stopped;

    public bool Waiting => _attempt is not null;

    public void Reset()
    {
        _highSurrogate = '\0';
        _attempt = null;
        _pending = null;
        _stopped = false;
    }

    public void WaitFor(object attempt)
    {
        if (ReferenceEquals(_attempt, attempt)) return;
        Reset();
        _attempt = attempt;
    }

    public void StopCollecting()
    {
        _highSurrogate = '\0';
        _stopped = true;
    }

    public bool TryFinish(object attempt, bool focusedTarget, bool pageReady, bool shellOpen, out string text)
    {
        text = "";
        if (!Waiting) return false;
        if (!focusedTarget || !ReferenceEquals(_attempt, attempt))
        {
            Reset();
            return false;
        }
        if (!pageReady || !shellOpen) return false;
        text = _pending?.ToString() ?? "";
        Reset();
        return true;
    }

    /// <summary>The text to send for one received character, or null to send nothing.</summary>
    public string? Take(char character, bool control, bool alt, bool shift, bool backspaceSendsControlH)
    {
        if (!Waiting) return Decode(character, control, alt, shift, backspaceSendsControlH);
        if (char.IsControl(character) || control != alt)
            StopCollecting();
        if (!_stopped && Decode(character, control, alt, shift, backspaceSendsControlH) is { } text)
            (_pending ??= new()).Append(text);
        return null;
    }

    private string? Decode(char character, bool control, bool alt, bool shift, bool backspaceSendsControlH)
    {
        var high = _highSurrogate;
        _highSurrogate = '\0';
        // AltGr reports Ctrl and Alt together and types ordinary characters.
        if (control != alt) return null;
        if (char.IsHighSurrogate(character))
        {
            _highSurrogate = character;
            return null;
        }
        if (char.IsLowSurrogate(character)) return high == '\0' ? null : new string([high, character]);
        if (!char.IsControl(character)) return character.ToString();
        if (control || shift) return null;
        return character switch
        {
            '\r' or '\t' or '\x1b' => character.ToString(),
            '\b' => backspaceSendsControlH ? "\b" : "\x7f",
            _ => null,
        };
    }
}
