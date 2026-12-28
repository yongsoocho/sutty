using sutty.Setting;
using System.Diagnostics;
using System.Text.Json;

/// <summary>A window saves its own changes without undoing those of another window.</summary>
internal static class SettingsSharingSelfTests
{
    private const int Count = 20;

    public static async Task RunAsync()
    {
        var path = SettingsService.SettingsPath;
        Assert(SettingsService.Save(new AppSettings { Theme = "Dark", Language = "ko" }).Succeeded, "fixture save");
        SettingsService.ResetForTests();
        var current = SettingsService.Load();

        WriteAsOtherWindow(other =>
        {
            other.Theme = "Light";
            other.RecentConnectionTags = ["other"];
            // Connection and security choices of the other window.
            other.DefaultSshPort = 2222;
            other.SftpConflictPolicy = "Skip";
            other.TelnetPlaintextAcknowledged = true;
        });
        current.RightPanelOpen = !current.RightPanelOpen;
        var panel = current.RightPanelOpen;
        Assert(SettingsService.Save().Succeeded, "panel state save");
        var saved = Read();
        Assert(saved.Theme == "Light" && saved.RecentConnectionTags is ["other"] && saved.RightPanelOpen == panel,
            "an unrelated save keeps the theme of the other window");
        Assert(saved is { DefaultSshPort: 2222, SftpConflictPolicy: "Skip", TelnetPlaintextAcknowledged: true },
            "and its connection and security settings");

        Assert(SettingsService.Save().Succeeded && Read().Theme == "Light", "a repeated save still keeps it");

        current.Theme = "Violet Dusk";
        WriteAsOtherWindow(other => other.TerminalFontSize = 21);
        Assert(SettingsService.Save().Succeeded, "theme save");
        saved = Read();
        Assert(saved.Theme == "Violet Dusk" && saved.TerminalFontSize == 21,
            "the last change of one value wins and other values stay");

        // Two windows give the same free key to different pane actions. The one that saves last keeps it.
        foreach (var (first, last, key) in new[] { ("Merge", "Split", "Alt+KeyK"), ("Split", "Merge", "Alt+KeyJ") })
        {
            WriteAsOtherWindow(other => SetShortcut(other, first, key));
            SetShortcut(current, last, key);
            Assert(SettingsService.Save().Succeeded, $"{last} shortcut save");
            saved = Read();
            Assert(Shortcut(saved, last) == key && Shortcut(saved, first) == "",
                $"a key saved for {first} and then for {last} is kept for {last} only");
            SettingsService.ResetForTests();
            current = SettingsService.Load();
            Assert(Shortcut(current, last) == key && Shortcut(current, first) == "" &&
                   JsonSerializer.Serialize(current, SettingsJsonContext.Default.AppSettings) ==
                   JsonSerializer.Serialize(saved, SettingsJsonContext.Default.AppSettings),
                $"the next start reads what the {last} save wrote");
        }

        File.WriteAllText(path, "{broken");
        current.Language = "en";
        Assert(SettingsService.Save().Succeeded && Read() is { Language: "en", Theme: "Violet Dusk" },
            "a damaged file is replaced by the settings in use");

        File.Delete(path);
        Assert(SettingsService.Save().Succeeded && Read().Theme == "Violet Dusk", "a deleted file is written again");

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
        await KeepsChangesOfConcurrentProcessesAsync(path);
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

    private static string Shortcut(AppSettings settings, string action) =>
        action == "Split" ? settings.SplitPaneShortcut : settings.MergePaneShortcut;

    private static void SetShortcut(AppSettings settings, string action, string key)
    {
        if (action == "Split") settings.SplitPaneShortcut = key;
        else settings.MergePaneShortcut = key;
    }

    public static void RunWriter(string path, string value)
    {
        SettingsService.PathOverride = path;
        var settings = SettingsService.Load();
        // Both writers wait until the parent has started them.
        while (!File.Exists(path + ".go")) Thread.Sleep(1);
        for (var index = 1; index <= Count; index++)
        {
            if (value == "font") settings.TerminalFontSize = 8 + index;
            else settings.SftpRetryCount = index / 2;
            if (!SettingsService.Save().Succeeded) throw new InvalidOperationException("Settings writer could not save.");
        }
    }

    private static async Task KeepsChangesOfConcurrentProcessesAsync(string path)
    {
        var writers = new[] { "font", "retry" }.Select(value =>
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            // "dotnet test.dll" needs the assembly as its first argument.
            if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
                start.ArgumentList.Add(typeof(SettingsSharingSelfTests).Assembly.Location);
            foreach (var argument in new[] { "--settings-writer", path, value }) start.ArgumentList.Add(argument);
            return Process.Start(start)!;
        }).ToArray();
        try
        {
            File.WriteAllText(path + ".go", "");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            foreach (var writer in writers) await writer.WaitForExitAsync(timeout.Token);
            Assert(writers.All(writer => writer.ExitCode == 0), "both settings writers succeed");
        }
        finally
        {
            foreach (var writer in writers)
            {
                if (!writer.HasExited) writer.Kill();
                writer.Dispose();
            }
            File.Delete(path + ".go");
        }
        var saved = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings)!;
        Assert(saved is { TerminalFontSize: 8 + Count, SftpRetryCount: Count / 2 },
            $"each process keeps the values of the other, found {saved.TerminalFontSize} and {saved.SftpRetryCount}");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Settings sharing self-test failed: {name}.");
    }
}
