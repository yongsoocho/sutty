using sutty.UI.Services;

internal static class TerminalHandoffInputSelfTests
{
    public static void Run()
    {
        var input = new TerminalHandoffInput();
        string? Take(char c, bool control = false, bool alt = false, bool shift = false, bool controlH = false) =>
            input.Take(c, control, alt, shift, controlH);

        Assert(Take('x') == "x" && Take('X', shift: true) == "X" && Take('한') == "한" && Take(' ') == " ",
            "printable characters pass unchanged");
        Assert(Take('\r') == "\r" && Take('\t') == "\t" && Take('\x1b') == "\x1b",
            "Enter, Tab and Esc keep their bytes");
        Assert(Take('\b') == "\x7f" && Take('\b', controlH: true) == "\b",
            "Backspace follows its setting");
        // Ctrl+H, Ctrl+Backspace, Ctrl+C, Ctrl+D, Ctrl+F, Ctrl+V.
        foreach (var c in "\b\x7f\x03\x04\x06\x16")
        {
            Assert(Take(c, control: true) is null && Take(c, control: true, shift: true) is null &&
                   Take(c, control: true, controlH: true) is null, $"Ctrl key {(int)c} is never guessed");
        }
        Assert(Take('\t', shift: true) is null, "Shift+Tab is not sent as Tab");
        Assert(Take('x', alt: true) is null && Take('\0') is null && Take('\x9b') is null,
            "Alt keys, NUL and C1 controls are not sent");
        Assert(Take('@', control: true, alt: true) == "@", "AltGr characters pass");

        const string emoji = "🙂";
        Assert(Take(emoji[0]) is null && Take(emoji[1]) == emoji, "a surrogate pair is sent once, complete");
        Assert(Take(emoji[1]) is null, "a lone low surrogate is dropped");
        Assert(Take(emoji[0]) is null && Take('a') == "a" && Take(emoji[1]) is null,
            "a lone high surrogate does not join later input");
        Assert(Take(emoji[0]) is null, "high surrogate waits");
        input.Reset();
        Assert(Take(emoji[1]) is null, "a reset forgets half a character");
        Console.WriteLine("Terminal keyboard handover input self-tests passed.");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Terminal handover self-test failed: {name}.");
    }
}