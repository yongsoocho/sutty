using System;
using System.Runtime.InteropServices;

// Obtain the activated app PID from the shell instead of guessing from the
// process name. Reject an existing instance before taking ownership in PowerShell.
public static class SuttyTestActivation
{
    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class Manager { }

    [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager
    {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string app,
            [MarshalAs(UnmanagedType.LPWStr)] string args, uint options, out uint pid);
    }

    public static int Launch(string app)
    {
        uint pid;
        ((IManager)new Manager()).ActivateApplication(app, null, 0, out pid);
        return checked((int)pid);
    }

    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
