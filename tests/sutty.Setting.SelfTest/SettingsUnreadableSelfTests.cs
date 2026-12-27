using sutty.Setting;

/// <summary>A settings file that cannot be read at startup is never replaced by defaults.</summary>
internal static class SettingsUnreadableSelfTests
{
    public static async Task RunAsync()
    {
        // Other systems do not stop a reader that ignores the sharing mode.
        if (!OperatingSystem.IsWindows()) return;
        var path = SettingsService.SettingsPath;
        Assert(SettingsService.Save(new AppSettings { Theme = "Light", TerminalFontSize = 20 }).Succeeded, "fixture save");
        var before = File.ReadAllText(path);

        SettingsService.ResetForTests();
        var held = Hold();
        var release = Task.Run(async () => { await Task.Delay(60); held.Dispose(); });
        var loaded = SettingsService.Load();
        await release;
        Assert(loaded is { Theme: "Light", TerminalFontSize: 20 }, "a file locked for a moment is read");

        SettingsService.ResetForTests();
        using (Hold()) Assert(SettingsService.Load().TerminalFontSize == 13, "a file that stays locked starts with defaults");
        SettingsService.Current.RightPanelOpen = false;
        Assert(!SettingsService.Save().Succeeded && File.ReadAllText(path) == before,
            "an unread file is not replaced by defaults");
        Assert(!SettingsService.Save(new AppSettings { Theme = "Light" }).Succeeded && File.ReadAllText(path) == before,
            "nor by settings other than those in use");

        SettingsService.ResetForTests();
        Assert(SettingsService.Load().TerminalFontSize == 20, "the next start reads the kept file");
        SettingsService.Current.TerminalFontSize = 22;
        Assert(SettingsService.Save().Succeeded, "saving works again after a successful read");

        using (Hold()) SettingsService.Load();
        Assert(SettingsService.ResetToDefaults().Succeeded, "an explicit reset may replace the file");
        SettingsService.Current.TerminalFontSize = 15;
        Assert(SettingsService.Save().Succeeded, "saving works after the reset");
        SettingsService.ResetToDefaults();
        Console.WriteLine("Unreadable settings file self-tests passed.");

        FileStream Hold() => new(path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Unreadable settings self-test failed: {name}.");
    }
}
