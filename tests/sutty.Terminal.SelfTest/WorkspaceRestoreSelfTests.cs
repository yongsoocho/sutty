using sutty.Core.Terminal;

internal static class WorkspaceRestoreSelfTests
{
    public static void Run()
    {
        // Nobody touches anything: every tab comes to the front, then the one of the last run.
        var (panes, restore) = Start();
        foreach (var (index, tab) in new[] { (0, "A"), (1, "B"), (2, "C") }) Open(restore, index, tab);
        Check(panes.ActiveTab == "C" && restore.Selected(1) == "B", "the tab selected in the last run comes back");

        // B could not be opened. The numbers are those of the saved list, not of the open tabs.
        (panes, restore) = Start();
        Open(restore, 0, "A");
        restore.Opening(1);
        Open(restore, 2, "C");
        Open(restore, 3, "D");
        Check(restore.Selected(2) == "C" && restore.Selected(1) == "A" && restore.Selected(3) == "D",
            "a tab that failed to open does not shift the others");
        panes.Remove("C");
        Check(restore.Selected(2) == "A", "a tab closed meanwhile is not selected");

        // While C connects, the user picks A by hand and types there.
        (panes, restore) = Start();
        Open(restore, 0, "A");
        Open(restore, 1, "B");
        panes.Select("A");
        restore.UserChose();
        Open(restore, 2, "C");
        Open(restore, 3, "D");
        Check(panes.ActiveTab == "A" && restore.Selected(3) is null, "a picked tab stays in front to the end");
        Check(panes.AllTabs.SequenceEqual(["A", "B", "C", "D"]), "the other tabs still open, in their order");

        // While B connects, the user opens a tab. It is not one of the restored ones.
        (panes, restore) = Start();
        Open(restore, 0, "A");
        restore.Opening(1);
        restore.UserChose();
        panes.Add("mine");
        restore.Add("B");
        Open(restore, 2, "C");
        Check(panes.ActiveTab == "mine" && restore.Selected(1) is null, "a tab the user opened stays in front");

        // The user splits the window and works in the new, still empty pane.
        (panes, restore) = Start();
        Open(restore, 0, "A");
        Check(panes.SplitActive(PaneSplitDirection.Right, 1200, 900) == PaneSplitCheck.Allowed, "the window splits");
        restore.UserChose();
        panes.ActivatePane(panes.PaneIds.Single(id => panes.TabsIn(id).Count == 0));
        Open(restore, 1, "B");
        Check(panes.ActiveTab == "B", "an empty pane shows the first tab it gets");
        Open(restore, 2, "C");
        Check(panes.ActiveTab == "B", "and keeps it");
        Console.WriteLine("Workspace restore selection self-tests passed.");
    }

    private static (PaneWorkspace<string>, WorkspaceRestore<string>) Start()
    {
        var panes = new PaneWorkspace<string>();
        return (panes, new WorkspaceRestore<string>(panes));
    }

    private static void Open(WorkspaceRestore<string> restore, int index, string tab)
    {
        restore.Opening(index);
        restore.Add(tab);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Workspace restore test failed: " + message);
    }
}
