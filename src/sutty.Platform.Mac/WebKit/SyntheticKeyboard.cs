using System.Runtime.InteropServices;

namespace sutty.Platform.Mac.WebKit;

/// <summary>
/// Delivers key events to this app's own window through AppKit's normal dispatch. The packaged
/// app checks its keyboard path with this. It cannot reach another app and needs no permission.
/// </summary>
public static partial class SyntheticKeyboard
{
    private const nuint KeyDown = 10;
    private const nuint KeyUp = 11;

    [Flags]
    public enum Modifiers : ulong
    {
        None = 0,
        Control = 1 << 18,
        Option = 1 << 19,
        Command = 1 << 20,
    }

    // The two last parameters use their real sizes: Apple's arm64 ABI packs stack arguments.
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint CreateKeyEvent(nint receiver, nint selector, nuint type, double x, double y,
        nuint flags, double timestamp, nint windowNumber, nint context, nint characters,
        nint charactersIgnoringModifiers, byte isRepeat, ushort keyCode);

    /// <param name="view">A view inside the window that receives the key.</param>
    /// <param name="character">The character the key produces with its modifiers.</param>
    /// <param name="plainCharacter">The character of the same key without modifiers.</param>
    /// <param name="keyCode">The macOS virtual key code.</param>
    public static void Press(nint view, char character, char plainCharacter, ushort keyCode, Modifiers modifiers)
    {
        var window = ObjectiveC.Call(view, "window");
        if (window == 0)
            throw new InvalidOperationException("The view is not in a window.");
        var application = ObjectiveC.Call(ObjectiveC.Class("NSApplication"), "sharedApplication");
        foreach (var type in (ReadOnlySpan<nuint>)[KeyDown, KeyUp])
        {
            var key = CreateKeyEvent(ObjectiveC.Class("NSEvent"), ObjectiveC.Selector(
                "keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"),
                type, 0, 0, (nuint)(ulong)modifiers, Environment.TickCount64 / 1000.0,
                ObjectiveC.Call(window, "windowNumber"), 0,
                ObjectiveC.Text(character.ToString()), ObjectiveC.Text(plainCharacter.ToString()), 0, keyCode);
            ObjectiveC.Call(application, "sendEvent:", key);
        }
    }

    /// <summary>The window server's number, for a capture of just this window.</summary>
    public static nint WindowNumber(nint view) => ObjectiveC.Call(ObjectiveC.Call(view, "window"), "windowNumber");
}
