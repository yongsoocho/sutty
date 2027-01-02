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
        Startup();
        Console.WriteLine("Terminal keyboard handover input self-tests passed.");
    }

    private static void Startup()
    {
        var input = new TerminalHandoffInput();
        var shell = new object();
        string? Type(char c, bool control = false, bool alt = false, bool shift = false) =>
            input.Take(c, control, alt, shift, backspaceSendsControlH: false);
        void Buffer(string value)
        {
            foreach (var c in value) Assert(Type(c) is null, "nothing sent while starting");
        }
        string Finish()
        {
            Assert(input.TryFinish(shell, true, true, true, out var text), "same focused shell can take the keyboard");
            Assert(!input.TryFinish(shell, true, true, true, out _), "duplicate ready cannot resend or refocus");
            return text;
        }

        foreach (var (page, open) in new[] { (false, false), (true, false), (false, true) })
        {
            input.WaitFor(shell);
            Buffer("i");
            Assert(!input.TryFinish(shell, true, page, open, out _), "page and shell must both be ready");
            input.WaitFor(shell); // Loaded or another focus request for the same tab.
            Buffer("p");
            Assert(Finish() + Type('q') == "ipq", "first input precedes the next handover key exactly once");
        }
        foreach (var stop in "\r\t\x1b\b\x03")
        {
            input.WaitFor(shell);
            Buffer("ls");
            Assert(Type(stop, control: stop == '\x03') is null, "no control character sent");
            Buffer("cd");
            Assert(Finish() == "ls", "keep only the printable prefix");
        }
        input.WaitFor(shell);
        Buffer("한 🙂");
        Assert(Type('X', shift: true) is null && Type('@', control: true, alt: true) is null, "Shift and AltGr wait");
        Buffer("\ud800");
        input.StopCollecting(); // A shortcut without CharacterReceived.
        Buffer("\udc00cd");
        Assert(Finish() == "한 🙂X@", "committed text only, no partial character or later input");
        Assert(Type('\r') == "\r" && Type('\t') == "\t" && Type('\b') == "\x7f", "normal keys after startup");

        foreach (var (target, attempt) in new[] { (false, shell), (true, new object()) })
        {
            input.WaitFor(shell);
            Buffer("ip\ud800");
            Assert(!input.TryFinish(attempt, target, true, true, out _), "lost focus or replaced shell");
            Assert(!input.TryFinish(shell, true, true, true, out _), "late ready cannot restore the abandoned target");
        }
        input.WaitFor(shell);
        Buffer("ip\ud800");
        input.Reset(); // Tab/pane switch, panel, close or failed launch.
        Assert(!input.TryFinish(shell, true, true, true, out _), "cancelled start cannot take focus");
        input.WaitFor(shell);
        Buffer("\udc00q");
        Assert(Finish() == "q", "reselection starts clean");

        var other = new TerminalHandoffInput();
        var sameTitle = new string("CMD".ToCharArray());
        var otherTitle = new string("CMD".ToCharArray());
        input.WaitFor(sameTitle);
        Buffer("ip");
        other.WaitFor(otherTitle);
        Assert(!input.TryFinish(otherTitle, true, true, true, out _) &&
               other.TryFinish(otherTitle, true, true, true, out var received) && received.Length == 0,
            "equal labels cannot transfer input between tabs");
        input.WaitFor(shell);
        Buffer("ip");
        input.WaitFor(new object());
        Assert(!input.TryFinish(shell, true, true, true, out _), "old ready cannot flush a replacement");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Terminal handover self-test failed: {name}.");
    }
}
