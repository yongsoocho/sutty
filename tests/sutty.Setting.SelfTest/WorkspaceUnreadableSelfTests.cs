using sutty.Setting;

/// <summary>A run that cannot read the tabs of the last one neither loses them nor stops saving.</summary>
internal static class WorkspaceUnreadableSelfTests
{
    public static void Run()
    {
        var path = WorkspaceStateStore.WorkspacePath;
        var opened = new WorkspaceTabState { Kind = WorkspaceTabKinds.SavedHost, SavedHostId = "opened-in-this-run" };
        var another = new WorkspaceTabState { Kind = WorkspaceTabKinds.SavedHost, SavedHostId = "opened-later" };

        // Busy at startup and still busy at the first tab change.
        Assert(Save(new WorkspaceTabState(), new WorkspaceTabState { LocalShell = WorkspaceLocalShells.CommandPrompt },
            new WorkspaceTabState { Kind = WorkspaceTabKinds.SavedHost, SavedHostId = "last-run" }).Succeeded, "the tabs of the last run are saved");
        var last = WorkspaceStateStore.Load();
        Assert(last.Tabs.Count == 3, "there are tabs to lose");
        var before = File.ReadAllText(path);
        using (Hold(path))
        {
            Assert(WorkspaceStateStore.Load().Tabs.Count == 0, "a workspace file that stays busy opens no tabs");
            Assert(!Save(opened).Succeeded, "nothing is saved over tabs that are not known");
        }
        Assert(File.ReadAllText(path) == before, "the file is unchanged while it cannot be read");

        // Free again: this run saves its own tabs without a restart, and keeps the missed ones.
        Assert(Save(opened).Succeeded, "saving works again as soon as the file can be read");
        Assert(Keys(ReadBack()).SequenceEqual([Key(opened), .. last.Tabs.Select(Key)]), "the missed tabs stay behind the open ones");
        Assert(Save(opened, another).Succeeded &&
               Keys(ReadBack()).SequenceEqual([Key(opened), Key(another), .. last.Tabs.Select(Key)]), "later saves keep them too");
        Assert(Save(last.Tabs[0]).Succeeded && Keys(ReadBack()).SequenceEqual(last.Tabs.Select(Key)),
            "a missed tab that is open again is not kept twice");
        Assert(Save(Enumerable.Range(0, 16).Select(index => new WorkspaceTabState
               { Kind = WorkspaceTabKinds.SavedHost, SavedHostId = $"host-{index}" }).ToArray()).Succeeded &&
               ReadBack().Tabs is { Count: 16 } full && full[^1].SavedHostId == "host-15", "open tabs have priority within the limit");

        // The next run knows all tabs, so what it saves is all there is.
        Assert(WorkspaceStateStore.Load().Tabs.Count == 16 && Save(opened).Succeeded &&
               Keys(WorkspaceStateStore.Load()).SequenceEqual([Key(opened)]), "the next run saves its own tabs only");

        // Turning the restore off clears everything, also what was missed.
        using (Hold(path)) WorkspaceStateStore.Load();
        Assert(Save(another).Succeeded && ReadBack().Tabs.Count == 2, "a missed tab is kept");
        Assert(WorkspaceStateStore.Clear().Succeeded && !File.Exists(path) && WorkspaceStateStore.Clear().Succeeded,
            "clearing removes the file, and a missing one is no error");
        Assert(Save(another).Succeeded && Keys(ReadBack()).SequenceEqual([Key(another)]), "nothing comes back after clearing");

        // Access denied is not the same as no file, although File.Exists says so for both.
        Directory.CreateDirectory(path + ".folder");
        var normal = WorkspaceStateStore.PathOverride;
        try
        {
            WorkspaceStateStore.PathOverride = path + ".folder";
            Assert(!File.Exists(WorkspaceStateStore.WorkspacePath) && WorkspaceStateStore.Load().Tabs.Count == 0, "a refused file opens no tabs");
            Assert(Save(opened) is { Succeeded: false, Error: IOException { InnerException: UnauthorizedAccessException } },
                "a refused file is not taken for a missing one");
        }
        finally
        {
            WorkspaceStateStore.PathOverride = normal;
            Directory.Delete(path + ".folder");
        }

        // A damaged file holds nothing to keep.
        File.WriteAllText(path, "{ damaged");
        Assert(WorkspaceStateStore.Load().Tabs.Count == 0 && Save(opened).Succeeded &&
               Keys(WorkspaceStateStore.Load()).SequenceEqual([Key(opened)]), "a damaged file is replaced");
        Console.WriteLine("Unreadable workspace self-tests passed.");
    }

    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    private static WorkspaceSaveResult Save(params WorkspaceTabState[] tabs) =>
        WorkspaceStateStore.Save(new WorkspaceSnapshot { Tabs = [.. tabs], SelectedIndex = 0 });

    // Without Load, which would start a new run.
    private static WorkspaceSnapshot ReadBack() => System.Text.Json.JsonSerializer.Deserialize<WorkspaceSnapshot>(
        File.ReadAllText(WorkspaceStateStore.WorkspacePath))!;

    private static IEnumerable<string> Keys(WorkspaceSnapshot snapshot) => snapshot.Tabs.Select(Key);

    // A saved host has no local shell once it is stored.
    private static string Key(WorkspaceTabState tab) => tab.Kind == WorkspaceTabKinds.SavedHost ? tab.SavedHostId : tab.LocalShell;

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Unreadable workspace self-test failed: {name}.");
    }
}
