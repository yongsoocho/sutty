using sutty.Core.Terminal;

internal static class LastSessionCloseSelfTests
{
    public static void Run()
    {
        Check(!LastSessionClosePolicy.ShouldCloseApplication(false, 1, 0), "the default keeps Sutty open after its last session");
        Check(LastSessionClosePolicy.ShouldCloseApplication(true, 1, 0), "the option closes Sutty with its last session");
        Check(!LastSessionClosePolicy.ShouldCloseApplication(true, 2, 0), "closing one of several sessions never closes Sutty");
        Check(!LastSessionClosePolicy.ShouldCloseApplication(true, 0, 0), "a window without sessions, as at startup, stays open");
        Check(!LastSessionClosePolicy.ShouldCloseApplication(true, 1, 1), "a session on its way in keeps the window for it");
        Console.WriteLine("Last-session close option self-tests passed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Last-session close test failed: " + message);
    }
}
