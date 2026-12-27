namespace sutty.UI.Services;

/// <summary>
/// Characters typed while a terminal page is taking over the keyboard (#172). Only keys whose
/// bytes are certain are passed on, with the bytes the page itself would send. The character alone
/// cannot tell Ctrl+H from Backspace or Ctrl+Shift+C from Ctrl+C, so other keys are dropped, as
/// they were before.
/// </summary>
internal sealed class TerminalHandoffInput
{
    private char _highSurrogate;

    /// <summary>Forgets half a character, so it never joins the input of a later handover.</summary>
    public void Reset() => _highSurrogate = '\0';

    /// <summary>The text to send for one received character, or null to send nothing.</summary>
    public string? Take(char character, bool control, bool alt, bool shift, bool backspaceSendsControlH)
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