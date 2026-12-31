namespace sutty.Setting;

/// <summary>
/// One key combination for a split-pane command, stored as text such as
/// "Ctrl+Shift+Backslash". Key names follow the browser's KeyboardEvent.code, so the terminal
/// page and the app window compare the same value. Empty text means no shortcut.
/// </summary>
public readonly record struct PaneShortcut(string Key, bool Ctrl, bool Alt, bool Shift)
{
    public const string DefaultSplit = "Alt+Backslash";
    public const string DefaultSplitDown = "Alt+Shift+Backslash";
    public const string DefaultMerge = "Ctrl+Shift+Backslash";
    public const string DefaultAcceptSuggestion = "Ctrl+Semicolon";

    // Win32 virtual keys. The Korean won key and the English backslash key are both VK_OEM_5.
    // VK_OEM_102 is the extra backslash key of ISO keyboards.
    private static readonly Dictionary<int, string> KeyNames = CreateKeyNames();

    private static Dictionary<int, string> CreateKeyNames()
    {
        var names = new Dictionary<int, string>
        {
            [0xDC] = "Backslash", [0xE2] = "Backslash", [0xBD] = "Minus", [0xBB] = "Equal",
            [0xDB] = "BracketLeft", [0xDD] = "BracketRight", [0xBA] = "Semicolon", [0xDE] = "Quote",
            [0xBC] = "Comma", [0xBE] = "Period", [0xBF] = "Slash", [0xC0] = "Backquote",
        };
        for (var key = 'A'; key <= 'Z'; key++) names[key] = "Key" + key;
        for (var number = 1; number <= 12; number++) names[0x6F + number] = "F" + number;
        return names;
    }

    public static PaneShortcut? FromKeyPress(int virtualKey, bool ctrl, bool alt, bool shift) =>
        KeyNames.TryGetValue(virtualKey, out var name) ? new PaneShortcut(name, ctrl, alt, shift) : null;

    public static bool TryParse(string? text, out PaneShortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 64) return false;
        var parts = text.Split('+');
        var modifiers = parts[..^1];
        if (modifiers.Distinct().Count() != modifiers.Length ||
            modifiers.Any(part => part is not ("Ctrl" or "Alt" or "Shift")) ||
            !KeyNames.ContainsValue(parts[^1]))
            return false;
        shortcut = new PaneShortcut(parts[^1],
            modifiers.Contains("Ctrl"), modifiers.Contains("Alt"), modifiers.Contains("Shift"));
        return shortcut.IsAllowed;
    }

    /// <summary>
    /// Needs Ctrl or Alt, so typing is never taken. AltGr arrives as Ctrl+Alt and types
    /// characters, and the listed combinations already have a meaning in Sutty or Windows.
    /// </summary>
    public bool IsAllowed => Ctrl != Alt && !(this switch
    {
        { Ctrl: true, Shift: false } => Key is "KeyC" or "KeyV" or "KeyX" or "KeyA" or "KeyZ" or "KeyY" or
            "KeyT" or "KeyF" or "Comma",
        { Ctrl: true, Shift: true } => Key is "KeyC" or "KeyV" or "KeyF",
        _ => Key is "F4",
    });

    // Keep existing pane bindings intact. New acceptance keys must also leave shell history,
    // app tab actions and the Windows close/window-menu shortcuts alone.
    public bool CanAcceptSuggestion => IsAllowed && !(this switch
    {
        { Ctrl: true, Shift: false } => Key is "KeyR" or "KeyN" or "KeyW" or "KeyH" or "KeyI" or "KeyJ" or "KeyM" or "BracketLeft" or "F4",
        { Ctrl: true, Shift: true } => Key is "KeyN" or "KeyW" or "KeyR",
        _ => false,
    });

    /// <summary>Keeps an empty value, which turns the shortcut off, and replaces an invalid one.</summary>
    public static string Normalize(string? text, string fallback) =>
        text is { Length: 0 } ? "" : TryParse(text, out var shortcut) ? shortcut.ToString() : fallback;

    public override string ToString() =>
        (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + Key;

    /// <summary>The label for menus and Settings. Empty when the shortcut is off.</summary>
    public static string Display(string? text, bool korean)
    {
        if (!TryParse(text, out var shortcut)) return "";
        var key = shortcut.Key switch
        {
            "Backslash" => korean ? "₩" : "\\",
            "Minus" => "-", "Equal" => "=", "BracketLeft" => "[", "BracketRight" => "]",
            "Semicolon" => ";", "Quote" => "'", "Comma" => ",", "Period" => ".", "Slash" => "/",
            "Backquote" => "`",
            var name => name.StartsWith("Key", StringComparison.Ordinal) ? name[3..] : name,
        };
        return (shortcut.Ctrl ? "Ctrl+" : "") + (shortcut.Alt ? "Alt+" : "") + (shortcut.Shift ? "Shift+" : "") + key;
    }
}
