using sutty.Setting;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;

if (args.Length > 0 && args[0] == "--export-theme-palettes")
{
    if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]))
        throw new ArgumentException("Expected --export-theme-palettes <output-path>.");
    var outputPath = Path.GetFullPath(args[1]);
    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
    var palettes = ThemeCatalog.Presets.Select(theme =>
    {
        var palette = ApplicationPalette.Create(theme);
        return new
        {
            theme.Id, theme.Name, theme.IsDark, theme.Background, theme.Foreground, theme.AnsiColors,
            palette.RailTop, palette.RailBottom, palette.Colors,
        };
    });
    File.WriteAllText(outputPath, JsonSerializer.Serialize(palettes, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    }));
    Console.WriteLine($"Exported {ThemeCatalog.Presets.Count} theme palettes to {outputPath}.");
    return;
}

if (args.Length == 3 && args[0] == "--settings-writer")
{
    SettingsSharingSelfTests.RunWriter(args[1], args[2]);
    return;
}

var scratch = Path.Combine(Path.GetTempPath(), $"sutty-setting-self-test-{Guid.NewGuid():N}");
Directory.CreateDirectory(scratch);
SettingsService.PathOverride = Path.Combine(scratch, "settings.json");
WorkspaceStateStore.PathOverride = Path.Combine(scratch, "workspace.json");

try
{
    var originalUiCulture = CultureInfo.CurrentUICulture;
    try
    {
        foreach (var (locale, expected) in new[] { ("ko-KR", "ko"), ("en-US", "en"), ("ja-JP", "en"), ("", "en") })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            File.Delete(SettingsService.SettingsPath);
            Assert(SettingsService.Load().Language == expected, "first run language follows the OS display language");
            File.WriteAllText(SettingsService.SettingsPath, "{}");
            Assert(SettingsService.Load().Language == expected, "missing language follows the OS display language");
            var savedLanguage = expected == "ko" ? "en" : "ko";
            File.WriteAllText(SettingsService.SettingsPath, JsonSerializer.Serialize(new { Language = savedLanguage }));
            Assert(SettingsService.Load().Language == savedLanguage, "explicit language survives a different display language");
        }
    }
    finally { CultureInfo.CurrentUICulture = originalUiCulture; }

    Assert(new AppSettings().TerminalMode == "Terminal", "fresh terminal default");
    Assert(new AppSettings().AutoCloseDisconnectedTabs, "ended shell tabs close by default");
    Assert(!new AppSettings().CloseApplicationWithLastSession, "Sutty stays open after its last session by default");
    Assert(!new AppSettings().TelnetPlaintextAcknowledged, "the Telnet plaintext warning is shown by default");
    Assert(new AppSettings().TerminalCursorStyle == "bar", "fresh cursor is a thin vertical bar");
    Assert(new AppSettings { TerminalMode = "Repl" }.TerminalMode == "Repl",
        "legacy Repl preference preserved");

    foreach (var (shortcutJson, right, down, merge) in new[]
    {
        ("{}", "Alt+Backslash", "Alt+Shift+Backslash", "Ctrl+Shift+Backslash"),
        ("""{"SplitPaneShortcut":"Ctrl+Backslash","MergePaneShortcut":""}""",
            "Ctrl+Backslash", "Alt+Shift+Backslash", ""),
        ("""{"SplitPaneShortcut":"","MergePaneShortcut":"Shift+Alt+Backslash"}""",
            "", "", "Alt+Shift+Backslash"),
        ("""{"MergePaneShortcut":"Alt+Backslash","SplitPaneDownShortcut":"Alt+KeyD"}""",
            "", "Alt+KeyD", "Alt+Backslash"),
        ("""{"SplitPaneShortcut":"Alt+KeyD","MergePaneShortcut":"Alt+KeyD","SplitPaneDownShortcut":""}""",
            "Alt+KeyD", "", ""),
    })
    {
        File.WriteAllText(SettingsService.SettingsPath, shortcutJson);
        var shortcutSettings = SettingsService.Load();
        Assert(SettingsService.Save(shortcutSettings).Succeeded, "save pane shortcuts");
        var reloaded = SettingsService.Load();
        Assert((reloaded.SplitPaneShortcut, reloaded.SplitPaneDownShortcut, reloaded.MergePaneShortcut) ==
            (right, down, merge), "pane shortcuts survive migration, collisions, and reload");
    }

    Assert(PaneShortcut.Display(new AppSettings().AcceptInlineSuggestionShortcut, true) == "Ctrl+;" &&
        new AppSettings().TerminalInlineSuggestions, "inline suggestions on with Ctrl+; by default");
    foreach (var reserved in new[] { "Ctrl+KeyC", "Ctrl+KeyR", "Ctrl+Shift+KeyW", "Ctrl+Shift+KeyN",
        "Ctrl+Shift+KeyR", "Alt+F4", "Ctrl+KeyT", "Ctrl+Comma", "Ctrl+KeyI", "Shift+Tab", "Enter", "Escape" })
        Assert(!PaneShortcut.TryParse(reserved, out var key) || !key.CanAcceptSuggestion,
            "reserved terminal shortcut: " + reserved);
    File.WriteAllText(SettingsService.SettingsPath, """{"SplitPaneShortcut":"Ctrl+Semicolon"}""");
    var inline = SettingsService.Load();
    Assert(inline.TerminalInlineSuggestions && inline.SplitPaneShortcut == "Ctrl+Semicolon" &&
        inline.AcceptInlineSuggestionShortcut == "", "preserve a prior shortcut on update");
    inline.TerminalInlineSuggestions = false;
    inline.AcceptInlineSuggestionShortcut = "Alt+KeyD";
    Assert(SettingsService.Save(inline).Succeeded &&
        SettingsService.Load() is { TerminalInlineSuggestions: false, AcceptInlineSuggestionShortcut: "Alt+KeyD",
            SplitPaneShortcut: "Ctrl+Semicolon", EnableCommandSuggestions: true },
        "inline toggle and custom key persist independently of REPL suggestions");
    File.WriteAllText(SettingsService.SettingsPath, """{"AcceptInlineSuggestionShortcut":"Ctrl+KeyR"}""");
    Assert(SettingsService.Load().AcceptInlineSuggestionShortcut == "Ctrl+Semicolon",
        "recover from a protected acceptance shortcut");

    foreach (var (settingsJson, expectedCursor) in new[]
    {
        ("{}", "bar"),
        ("{\"TerminalCursorStyle\":\"underline\"}", "bar"),
        ("{\"TerminalCursorStyle\":\"block\"}", "block"),
        ("{\"TerminalCursorStyle\":\"underline\",\"TerminalCursorPreferenceVersion\":1}", "underline"),
    })
    {
        File.WriteAllText(SettingsService.SettingsPath, settingsJson);
        var cursorSettings = SettingsService.Load();
        Assert(cursorSettings.TerminalCursorStyle == expectedCursor,
            "legacy cursor default migrates once while explicit versioned choices survive");
        Assert(cursorSettings.TerminalCursorPreferenceVersion == 1, "cursor migration is marked");
        cursorSettings.TerminalCursorStyle = "underline";
        Assert(SettingsService.Save(cursorSettings).Succeeded &&
               SettingsService.Load().TerminalCursorStyle == "underline",
            "an underline chosen after migration survives save and reload");
    }

    // R16: what a new SSH or Telnet session starts with. Only a known encoding is kept.
    Assert(new AppSettings().TerminalEncoding == "UTF-8", "a new remote session reads UTF-8 by default");
    foreach (var (settingsJson, expectedEncoding) in new[]
    {
        ("{}", "UTF-8"),
        ("{\"TerminalEncoding\":\"euc-kr\"}", "EUC-KR"),
        ("{\"TerminalEncoding\":\" CP949 \"}", "CP949"),
        ("{\"TerminalEncoding\":\"ISO-8859-1\"}", "ISO-8859-1"),
        ("{\"TerminalEncoding\":\"KOI8-R\"}", "UTF-8"),
    })
    {
        File.WriteAllText(SettingsService.SettingsPath, settingsJson);
        var encodingSettings = SettingsService.Load();
        Assert(encodingSettings.TerminalEncoding == expectedEncoding,
            "a file from before the setting or with an unknown encoding starts with UTF-8, a known one is kept");
        encodingSettings.TerminalEncoding = "EUC-KR";
        Assert(SettingsService.Save(encodingSettings).Succeeded &&
               SettingsService.Load().TerminalEncoding == "EUC-KR",
            "a chosen terminal encoding survives save and reload");
    }

    File.WriteAllText(SettingsService.SettingsPath, """
        {
          "Theme": "Dark",
          "Language": "en",
          "TerminalFontFamily": "Cascadia Mono",
          "TerminalFontSize": 13,
          "TerminalTheme": "untrusted-theme",
          "TerminalCursorStyle": "giant-block",
          "TerminalCursorBlink": false,
          "TerminalScrollbackLines": 999999,
          "TerminalLongPasteLines": 0,
          "MergePaneShortcut": "Ctrl+KeyC",
          "TerminalScreenReaderMode": true,
          "LoadLocalShellProfile": false,
          "EnableStructuredTextHighlighting": true,
          "EnableSeverityHighlighting": true,
          "EnableCommandSuggestions": true,
          "AcceptSuggestionWithTab": true,
          "DefaultSshPort": 70000,
          "DefaultKeepAliveSeconds": 30,
          "SftpRetryEnabled": false,
          "SftpRetryCount": 99,
          "SftpVerificationMode": "unsupported",
          "SftpConflictPolicy": "unexpected",
          "LastAuthMethod": "PublicKey",
          "RecentPrivateKeyPaths": [],
          "RecentConnectionTags": ["prod", "prod"],
          "TerminalMode": "Raw",
          "HistoryRetentionDays": 60,
          "HistoryTopHostCount": 99,
          "MainWindowWidth": 1360,
          "MainWindowHeight": 850,
          "SettingWindowWidth": 520,
          "SettingWindowHeight": 660,
          "RightPanelWidth": 316,
          "RestoreWorkspaceOnStartup": true,
          "ConfirmWorkspaceRestore": true
        }
        """);

    var loaded = SettingsService.Load();
    Assert(loaded.Language == "en", "legacy PascalCase setting load");
    Assert(loaded.TerminalMode == "Terminal", "legacy terminal-mode migration");
    Assert(loaded.DefaultSshPort == 65_535, "port range normalization");
    Assert(!loaded.SftpRetryEnabled, "SFTP retry toggle load");
    Assert(loaded.SftpRetryCount == 10, "SFTP retry-count upper bound");
    Assert(loaded.SftpVerificationMode == "Sha256", "SFTP verification-mode normalization");
    Assert(loaded.SftpConflictPolicy == "Ask", "SFTP conflict-policy normalization");
    Assert(loaded.RecentConnectionTags.SequenceEqual(["prod"]), "recent-tag deduplication");
    Assert(loaded.EnableStructuredTextHighlighting, "structured highlighting setting load");
    Assert(loaded.EnableSeverityHighlighting, "severity highlighting setting load");
    Assert(loaded.EnableCommandSuggestions, "suggestion setting load");
    Assert(loaded.TerminalTheme == "FollowApplication", "terminal theme allowlist normalization");
    Assert(loaded.TerminalCursorStyle == "bar", "terminal cursor normalization");
    Assert(loaded.TerminalScrollbackLines == 50_000, "terminal scrollback upper bound");
    Assert(!loaded.TerminalCursorBlink, "terminal cursor-blink setting load");
    Assert(loaded.TerminalContrastCorrection, "settings saved before contrast correction keep it on");
    Assert(loaded.TerminalConfirmLongPaste && loaded.TerminalLongPasteCharacters == 1_000,
        "settings saved before the long-paste question use its defaults");
    Assert(loaded.TerminalLongPasteLines == 2, "long-paste line lower bound");
    Assert(loaded.TerminalScreenReaderMode, "terminal accessibility setting load");
    Assert(!loaded.LoadLocalShellProfile, "local shell-profile setting load");
    Assert(loaded.AutoCloseDisconnectedTabs, "legacy settings without the tab-close preference retain the default enabled behavior");
    Assert(!loaded.CloseApplicationWithLastSession, "settings saved before the last-session option keep Sutty open");
    Assert(loaded.RestoreWorkspaceOnStartup && loaded.ConfirmWorkspaceRestore,
        "workspace restore settings load");

    Assert(loaded is { MainWindowWidth: 1360, MainWindowHeight: 850, RightPanelWidth: 400 },
        "sizes from an earlier version stay as they are");
    Assert(!loaded.HostListAsRows, "settings saved before the host list view keep the cards");
    loaded.HostListAsRows = true;
    loaded.RightPanelWidth = 420;
    loaded.LastAiProvider = "OpenAi";
    loaded.LastAiModel = "gpt-6.3-astra";
    loaded.LastAiEffort = "High";
    loaded.TerminalTheme = "SlateBlue";
    loaded.TerminalCursorStyle = "bar";
    loaded.TerminalScrollbackLines = 12_000;
    loaded.TerminalFontFamily = "Courier New";
    loaded.TerminalContrastCorrection = false;
    Assert(loaded is { SplitPaneShortcut: PaneShortcut.DefaultSplit, MergePaneShortcut: PaneShortcut.DefaultMerge },
        "a missing or refused split shortcut uses its default");
    loaded.SplitPaneShortcut = "Alt+KeyD";
    loaded.MergePaneShortcut = "";
    loaded.TerminalConfirmLongPaste = false;
    loaded.TerminalLongPasteLines = 25;
    loaded.TerminalLongPasteCharacters = 5_000;
    loaded.SftpRetryEnabled = true;
    loaded.SftpRetryCount = 3;
    loaded.SftpVerificationMode = "SizeOnly";
    loaded.SftpConflictPolicy = "Rename";
    Assert(loaded is { VllmServer: "", VllmModel: "" }, "settings saved before vLLM name no server");
    (loaded.VllmServer, loaded.VllmModel) = ("http://gpu.lan:8000", "Qwen/Qwen3-8B");
    loaded.AutoCloseDisconnectedTabs = false;
    loaded.CloseApplicationWithLastSession = true;
    Assert(!loaded.TelnetPlaintextAcknowledged, "settings saved before Telnet still show the plaintext warning");
    loaded.TelnetPlaintextAcknowledged = true;
    var saved = SettingsService.Save(loaded);
    Assert(saved.Succeeded, "atomic setting save");
    Assert(!Directory.EnumerateFiles(scratch, "*.tmp").Any(), "setting temp cleanup");

    var json = JsonNode.Parse(File.ReadAllText(SettingsService.SettingsPath))!.AsObject();
    Assert(json["DefaultSshPort"]?.GetValue<int>() == 65_535, "PascalCase setting compatibility");
    Assert(!json.ContainsKey("HistoryTopHostCount") && !json.ContainsKey("SettingWindowWidth") &&
           !json.ContainsKey("SettingWindowHeight"), "a file with removed settings loads and drops them on save");
    Assert(SettingsService.Load() is { LastAiProvider: "OpenAi", LastAiModel: "gpt-6.3-astra", LastAiEffort: "High" },
        "last AI provider, model and effort survive reload");
    Assert(json["RightPanelWidth"]?.GetValue<int>() == 420, "panel-width persistence");
    Assert(json["HostListAsRows"]?.GetValue<bool>() == true, "host list view persistence");
    Assert(json["TerminalTheme"]?.GetValue<string>() == "SlateBlue", "terminal-theme persistence");
    Assert(json["TerminalCursorStyle"]?.GetValue<string>() == "bar", "terminal-cursor persistence");
    Assert(SettingsService.Load().TerminalFontFamily == "Courier New",
        "a terminal font outside the Settings list survives save and reload");
    Assert(json["TerminalScrollbackLines"]?.GetValue<int>() == 12_000, "terminal-scrollback persistence");
    Assert(json["TerminalContrastCorrection"]?.GetValue<bool>() == false &&
           !SettingsService.Load().TerminalContrastCorrection,
        "original terminal colors are persisted and loaded");
    Assert(SettingsService.Load() is
        { TerminalConfirmLongPaste: false, TerminalLongPasteLines: 25, TerminalLongPasteCharacters: 5_000 },
        "the long-paste choice and limits are persisted and loaded");
    Assert(SettingsService.Load() is { SplitPaneShortcut: "Alt+KeyD", MergePaneShortcut: "" },
        "a changed and a disabled split shortcut are persisted and loaded");
    Assert(json["SftpRetryEnabled"]?.GetValue<bool>() == true, "SFTP retry toggle persistence");
    Assert(json["SftpRetryCount"]?.GetValue<int>() == 3, "SFTP retry count persistence");
    Assert(json["SftpVerificationMode"]?.GetValue<string>() == "SizeOnly",
        "SFTP verification mode persistence");
    Assert(json["SftpConflictPolicy"]?.GetValue<string>() == "Rename",
        "SFTP conflict policy persistence");
    Assert(SettingsService.Load() is { VllmServer: "http://gpu.lan:8000", VllmModel: "Qwen/Qwen3-8B" },
        "the vLLM server and its model are persisted and loaded");
    Assert(json["AutoCloseDisconnectedTabs"]?.GetValue<bool>() == false && !SettingsService.Load().AutoCloseDisconnectedTabs,
        "keeping ended tabs is persisted and loaded as false");
    Assert(json["CloseApplicationWithLastSession"]?.GetValue<bool>() == true && SettingsService.Load().CloseApplicationWithLastSession,
        "closing Sutty with its last session is persisted and loaded");
    Assert(json["TelnetPlaintextAcknowledged"]?.GetValue<bool>() == true && SettingsService.Load().TelnetPlaintextAcknowledged,
        "accepting the Telnet plaintext warning is remembered");

    var workspaceTabs = Enumerable.Range(0, 20)
        .Select(index => index % 2 == 0
            ? new WorkspaceTabState
            {
                Kind = WorkspaceTabKinds.LocalTerminal,
            }
            : new WorkspaceTabState
            {
                Kind = WorkspaceTabKinds.SavedHost,
                SavedHostId = $"host-{index}",
            })
        .ToList();
    workspaceTabs.Insert(0, new WorkspaceTabState
    {
        Kind = WorkspaceTabKinds.SavedHost,
        SavedHostId = "../../unsafe",
    });
    var workspaceSaved = WorkspaceStateStore.Save(new WorkspaceSnapshot
    {
        Tabs = workspaceTabs,
        SelectedIndex = 99,
    });
    Assert(workspaceSaved.Succeeded, "workspace atomic save");
    if (OperatingSystem.IsWindows())
    {
        var original = File.ReadAllBytes(WorkspaceStateStore.WorkspacePath);
        using (var reader = File.Open(WorkspaceStateStore.WorkspacePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert(!WorkspaceStateStore.Save(new WorkspaceSnapshot()).Succeeded, "blocked replacement must fail");
        Assert(original.SequenceEqual(File.ReadAllBytes(WorkspaceStateStore.WorkspacePath)),
            "a persistent sharing conflict preserves the last complete workspace");
    }
    var workspace = WorkspaceStateStore.Load();
    Assert(workspace.Tabs.Count == 16, "workspace tab limit");
    Assert(WorkspaceStateStore.RequiresConfirmation(workspace, false),
        "saved SSH tabs require confirmation even with a legacy automatic restore preference");
    var localOnly = new WorkspaceSnapshot { Tabs = [new() { Kind = WorkspaceTabKinds.LocalTerminal }] };
    Assert(!WorkspaceStateStore.RequiresConfirmation(localOnly, false) &&
        WorkspaceStateStore.RequiresConfirmation(localOnly, true), "local-only workspace respects the preference");
    Assert(workspace.Tabs.All(tab => tab.Kind != WorkspaceTabKinds.SavedHost ||
                                     !tab.SavedHostId.Contains("..", StringComparison.Ordinal)),
        "workspace invalid Saved Host id rejection");
    Assert(workspace.SelectedIndex == 15, "workspace selected-index normalization");
    workspace.Tabs.Insert(0, new WorkspaceTabState { Kind = "UnknownTabKind" });
    Assert(WorkspaceStateStore.Save(workspace).Succeeded, "unknown workspace kind save");
    workspace = WorkspaceStateStore.Load();
    using (var held = new FileStream(WorkspaceStateStore.WorkspacePath, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        var reading = Task.Run(WorkspaceStateStore.Load);
        await Task.Delay(100);
        held.Dispose();
        Assert((await reading).Tabs.Count == WorkspaceStateStore.Load().Tabs.Count && WorkspaceStateStore.Load().Tabs.Count > 0,
            "a workspace file held for a moment by another program keeps its tabs");
    }
    WorkspaceUnreadableSelfTests.Run();
    Assert(workspace.Tabs.All(tab => tab.Kind != "UnknownTabKind"),
        "unknown workspace kind rejection");
    Assert(workspace.Tabs.All(tab => tab.LocalShell ==
                                     (tab.Kind == WorkspaceTabKinds.LocalTerminal
                                         ? WorkspaceLocalShells.PowerShell
                                         : "")),
        "workspace default local shell and Saved Host shell clearing");

    File.WriteAllText(WorkspaceStateStore.WorkspacePath, """
        {
          "Tabs": [
            { "Kind": "LocalTerminal" },
            { "Kind": "LocalTerminal", "LocalShell": "CommandPrompt" },
            { "Kind": "LocalTerminal", "LocalShell": "commandprompt" },
            { "Kind": "LocalTerminal", "LocalShell": "cmd.exe /c injected" },
            { "Kind": "LocalTerminal", "LocalShell": null },
            { "Kind": "SavedHost", "SavedHostId": "host-1", "LocalShell": "CommandPrompt" }
          ],
          "SelectedIndex": 1
        }
        """);
    workspace = WorkspaceStateStore.Load();
    Assert(workspace.Tabs.Select(tab => tab.LocalShell).SequenceEqual([
        WorkspaceLocalShells.PowerShell,
        WorkspaceLocalShells.CommandPrompt,
        WorkspaceLocalShells.CommandPrompt,
        WorkspaceLocalShells.PowerShell,
        WorkspaceLocalShells.PowerShell,
        "",
    ]), "workspace local-shell migration and allowlist");
    Assert(WorkspaceStateStore.Save(workspace).Succeeded, "workspace local-shell save");
    workspace = WorkspaceStateStore.Load();
    Assert(workspace.Tabs[1].LocalShell == WorkspaceLocalShells.CommandPrompt &&
           workspace.Tabs[0].LocalShell == WorkspaceLocalShells.PowerShell &&
           workspace.SelectedIndex == 1,
        "workspace shell selection round trip");
    var workspaceJson = File.ReadAllText(WorkspaceStateStore.WorkspacePath);
    var workspaceTabJson = JsonNode.Parse(workspaceJson)!["Tabs"]!.AsArray();
    Assert(workspaceTabJson.All(tab => tab!.AsObject().All(property =>
            property.Key is "Kind" or "SavedHostId" or "LocalShell")),
        "workspace tab schema excludes credentials and arbitrary commands");
    Assert(WorkspaceStateStore.Clear().Succeeded && !File.Exists(WorkspaceStateStore.WorkspacePath),
        "workspace clear");

    ThemeCatalogSelfTests.Run();
    SettingsAppearanceSelfTests.Run();
    SettingsResetSelfTests.Run(scratch);
    await SettingsSharingSelfTests.RunAsync();
    ShellStateSelfTests.Run();
    PaneShortcutSelfTests.Run();
    TerminalHandoffInputSelfTests.Run();
    await DialogTurnSelfTests.RunAsync();
    MultiSessionSelectionSelfTests.Run();
    CommandItemSelfTests.Run();
    SavedHostBindingSelfTests.Run();
    await LocalFileBrowserSelfTests.RunAsync(scratch);
    await SettingsUnreadableSelfTests.RunAsync();

    File.WriteAllText(SettingsService.SettingsPath, "{broken");
    SettingsService.ResetForTests();
    var recovered = SettingsService.Load();
    Assert(recovered.HistoryRetentionDays == 60, "corrupt setting fallback");
    Assert(recovered.SftpRetryEnabled && recovered.SftpRetryCount == 3 &&
           recovered.SftpVerificationMode == "Sha256" &&
           recovered.SftpConflictPolicy == "Ask",
        "corrupt setting fallback keeps SFTP retry defaults");

    Console.WriteLine("Settings load, normalization, and persistence self-tests passed.");
}
finally
{
    SettingsService.PathOverride = null;
    SettingsService.ResetForTests();
    WorkspaceStateStore.PathOverride = null;
    Directory.Delete(scratch, recursive: true);
}

static void Assert(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException($"Self-test failed: {name}.");
}
