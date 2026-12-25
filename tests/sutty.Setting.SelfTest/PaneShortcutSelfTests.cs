using sutty.Setting;

internal static class PaneShortcutSelfTests
{
    public static void Run()
    {
        Check(PaneShortcut.FromKeyPress(0xDC, false, true, false)?.ToString() == PaneShortcut.DefaultSplit &&
              PaneShortcut.FromKeyPress(0xDC, false, true, true)?.ToString() == PaneShortcut.DefaultSplitDown &&
              PaneShortcut.FromKeyPress(0xE2, true, false, true)?.ToString() == PaneShortcut.DefaultMerge,
            "the won and backslash keys give the defaults, and Shift tells them apart");
        Check(PaneShortcut.FromKeyPress(0x09, true, false, false) is null &&
              PaneShortcut.FromKeyPress(0x1B, false, false, false) is null &&
              PaneShortcut.FromKeyPress(0x31, false, true, false) is null, "Tab, Escape, and digits are not recorded");
        foreach (var text in new[] { "Backslash", "Shift+KeyA", "Ctrl+Alt+KeyQ", "Ctrl+KeyC", "Ctrl+Shift+KeyV",
                                     "Alt+F4", "Ctrl+Insert", "Ctrl+Ctrl+KeyQ", "ctrl+KeyQ", "Ctrl+", " " })
            Check(PaneShortcut.Normalize(text, "x") == "x", $"'{text}' is refused");
        Check(PaneShortcut.Normalize("Shift+Ctrl+KeyD", "x") == "Ctrl+Shift+KeyD" &&
              PaneShortcut.Normalize("Alt+F9", "x") == "Alt+F9", "other combinations are kept in one spelling");
        Check(PaneShortcut.Normalize("", "x") == "" && PaneShortcut.Normalize(null, "x") == "x",
            "an empty value stays off and a missing one gets the default");
        Check(PaneShortcut.Display("Ctrl+Shift+Backslash", korean: true) == "Ctrl+Shift+₩" &&
              PaneShortcut.Display("Ctrl+Backslash", korean: false) == "Ctrl+\\" &&
              PaneShortcut.Display("Alt+KeyD", korean: true) == "Alt+D" &&
              PaneShortcut.Display("", korean: true) == "", "labels name the key as printed");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Pane shortcuts: {message}");
    }
}
