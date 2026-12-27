using sutty.Setting;
using System.Text.Json;

/// <summary>A window saves its own changes without undoing those of another window.</summary>
internal static class SettingsSharingSelfTests
{
    public static void Run()
    {
        var path = SettingsService.SettingsPath;
        Assert(SettingsService.Save(new AppSettings { Theme = "Dark", Language = "ko" }).Succeeded, "fixture save");
        SettingsService.ResetForTests();
        var current = SettingsService.Load();

        WriteAsOtherWindow(other => { other.Theme = "Light"; other.RecentConnectionTags = ["other"]; });
        current.RightPanelOpen = !current.RightPanelOpen;
        var panel = current.RightPanelOpen;
        Assert(SettingsService.Save().Succeeded, "panel state save");
        var saved = Read();
        Assert(saved.Theme == "Light" && saved.RecentConnectionTags is ["other"] && saved.RightPanelOpen == panel,
            "an unrelated save keeps the theme of the other window");

        Assert(SettingsService.Save().Succeeded && Read().Theme == "Light", "a repeated save still keeps it");

        current.Theme = "Dracula";
        WriteAsOtherWindow(other => other.TerminalFontSize = 21);
        Assert(SettingsService.Save().Succeeded, "theme save");
        saved = Read();
        Assert(saved.Theme == "Dracula" && saved.TerminalFontSize == 21,
            "the last change of one value wins and other values stay");

        File.WriteAllText(path, "{broken");
        current.Language = "en";
        Assert(SettingsService.Save().Succeeded && Read() is { Language: "en", Theme: "Dracula" },
            "a damaged file is replaced by the settings in use");

        File.Delete(path);
        Assert(SettingsService.Save().Succeeded && Read().Theme == "Dracula", "a deleted file is written again");

        WriteAsOtherWindow(other => other.Theme = "Light");
        Assert(SettingsService.ResetToDefaults().Succeeded, "reset");
        Assert(JsonSerializer.Serialize(Read(), SettingsJsonContext.Default.AppSettings) ==
               JsonSerializer.Serialize(new AppSettings(), SettingsJsonContext.Default.AppSettings),
            "reset replaces every value, including those of another window");

        using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            SettingsService.Current.Theme = "Light";
            Assert(!SettingsService.Save().Succeeded, "a save that cannot get its turn is reported");
        }
        Assert(SettingsService.Save().Succeeded && Read().Theme == "Light", "the reported change is saved on retry");
        SettingsService.ResetToDefaults();
        Console.WriteLine("Settings shared by several windows self-tests passed.");

        AppSettings Read() => JsonSerializer.Deserialize(
            File.ReadAllText(path), SettingsJsonContext.Default.AppSettings)!;
        void WriteAsOtherWindow(Action<AppSettings> change)
        {
            var other = Read();
            change(other);
            File.WriteAllText(path, JsonSerializer.Serialize(other, SettingsJsonContext.Default.AppSettings));
        }
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Settings sharing self-test failed: {name}.");
    }
}
