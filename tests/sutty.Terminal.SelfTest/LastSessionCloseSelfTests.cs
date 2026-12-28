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

        // The window counts the tabs of every pane, so a session in another split keeps it open.
        var panes = new PaneWorkspace<string>();
        panes.Add("left");
        var left = panes.ActivePane;
        Check(panes.SplitActive(PaneSplitDirection.Right, 1200, 900) == PaneSplitCheck.Allowed, "the window splits");
        panes.ActivatePane(panes.PaneIds.Single(id => id != left));
        panes.Add("right");
        Check(!LastSessionClosePolicy.ShouldCloseApplication(true, panes.AllTabs.Count, 0),
            "a session in another split keeps Sutty open");
        panes.Remove("right");
        Check(LastSessionClosePolicy.ShouldCloseApplication(true, panes.AllTabs.Count, 0) &&
              !LastSessionClosePolicy.ShouldCloseApplication(false, panes.AllTabs.Count, 0),
            "the tab left after the split closes Sutty only with the option on");
        panes.Remove("left");
        Check(panes.AllTabs.Count == 0 && !LastSessionClosePolicy.ShouldCloseApplication(true, panes.AllTabs.Count, 0),
            "a window whose tabs are all closed stays open");
        Console.WriteLine("Last-session close option self-tests passed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Last-session close test failed: " + message);
    }
}
