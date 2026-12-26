using System;
using System.Runtime.InteropServices;

namespace sutty.UI.Views;

public sealed partial class MainWindow
{
    private const uint SystemCommandMessage = 0x0112; // WM_SYSCOMMAND
    private const nuint KeyMenuCommand = 0xF100; // SC_KEYMENU

    // Held for the life of the process: Windows keeps only the function pointer.
    private static readonly SubclassProcedure KeyMenuProcedure = IgnoreMenuLetter;

    /// <summary>
    /// WinUI passes the character of an Alt shortcut on to Windows even after the shortcut was
    /// handled. Windows then looks for a menu with that letter, and beeps because this window
    /// has no menu (#152). Only that lookup is dropped. The key messages themselves are not
    /// touched, so shortcuts, Alt+F4 and the terminal bell work as before.
    /// </summary>
    private void SilenceAltMenuLookup()
    {
        // The window that receives the keys while a WinUI control has the focus.
        for (IntPtr bridge = 0; (bridge = FindWindowEx(
                 WinRT.Interop.WindowNative.GetWindowHandle(this), bridge, null, null)) != 0;)
        {
            var input = FindWindowEx(bridge, 0, "InputSiteWindowClass", null);
            if (input != 0) SetWindowSubclass(input, KeyMenuProcedure, 1, 0);
        }
    }

    private static nint IgnoreMenuLetter(
        IntPtr window, uint message, nuint wParam, nint lParam, nuint id, nuint data) =>
        // lParam is the letter. Alt alone sends 0, and Alt+Space opens the window menu.
        message == SystemCommandMessage && (wParam & 0xFFF0) == KeyMenuCommand && lParam is not (0 or ' ')
            ? 0
            : DefSubclassProc(window, message, wParam, lParam);

    private delegate nint SubclassProcedure(
        IntPtr window, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(
        IntPtr window, SubclassProcedure procedure, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(IntPtr window, uint message, nuint wParam, nint lParam);
}
