using System.Text.Json;
using System.Text.Json.Nodes;

namespace sutty.Setting;

/// <summary>
/// Result of persisting application settings. Save failures are returned to the caller
/// so UI event handlers can report them without allowing file-system exceptions to escape.
/// </summary>
public readonly record struct SettingsSaveResult(bool Succeeded, Exception? Error)
{
    public static SettingsSaveResult Success() => new(true, null);
    public static SettingsSaveResult Failure(Exception error) => new(false, error);
}

/// <summary>
/// A save was refused because the settings file could not be read at startup. The file is left
/// as it is, and trying again does not help: changes made in this run are lost at the next start.
/// </summary>
public sealed class SettingsFileUnreadException() : IOException(
    "The settings file could not be read at startup and was left unchanged. Restart Sutty to load it.");

/// <summary>
/// %LOCALAPPDATA%\sutty\settings.json 에 설정을 저장/로드한다.
/// Current는 첫 접근 시 파일에서 읽어 캐시한다. 앱 시작 시 Load()를 한 번 호출할 것.
///
/// [저장소 선택: JSON vs SQLite]
/// 설정처럼 "객체 하나"를 통째로 읽고 쓰는 데이터는 JSON이 가장 단순하다
/// (스키마/마이그레이션/네이티브 DLL 불필요, 사람이 직접 열어 고칠 수 있음).
/// 접속 히스토리처럼 행이 늘어나는 목록 데이터가 생기면 그때 SQLite를 도입한다.
/// </summary>
public static class SettingsService
{
    /// <summary>
    /// Public compatibility identity for the normalized settings contract. Support
    /// bundles include only this number and never serialize the user's settings file.
    /// </summary>
    public const int SchemaVersion = 1;

    private static AppSettings? _current;
    // The values of _current when it was last read or saved. A value that still equals this one
    // was not changed here, so another window may have written a newer one.
    private static JsonObject? _unchanged;
    private static readonly object SaveGate = new();
    // The file exists but could not be read, so _current holds defaults instead of the user's settings.
    private static bool _unread;

    internal static string? PathOverride { get; set; }

    public static string SettingsPath => PathOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "sutty", "settings.json");

    public static AppSettings Current => _current ??= Load();

    public static AppSettings Load()
    {
        _unread = false;
        try
        {
            if (ReadFile() is { } text)
            {
                using var document = JsonDocument.Parse(text);
                var loaded = JsonSerializer.Deserialize(
                    document,
                    SettingsJsonContext.Default.AppSettings);
                if (loaded is not null)
                {
                    if (!document.RootElement.TryGetProperty(nameof(AppSettings.TerminalCursorPreferenceVersion), out _))
                        loaded.TerminalCursorPreferenceVersion = 0;
                    return Adopt(Normalize(loaded, document.RootElement));
                }
            }
        }
        catch (Exception error)
        {
            // 파일이 손상됐으면 기본값으로 시작한다. 읽지 못한 파일은 정상일 수 있으므로
            // 이 기본값으로 덮어쓰지 않도록 표시해 둔다.
            _unread = error is IOException or UnauthorizedAccessException;
        }
        return Adopt(Normalize(new AppSettings()));
    }

    /// <summary>
    /// Writes a complete JSON document to a same-directory temporary file, flushes it,
    /// then atomically replaces the previous file (or moves it into place on first save).
    /// Several windows share the file: saving <see cref="Current"/> writes only the values changed
    /// in this process and keeps the rest from disk. Other instances replace the whole document.
    /// Expected serialization and file-system failures are returned instead of thrown.
    /// </summary>
    public static SettingsSaveResult Save(AppSettings settings) => Save(settings, replaceUnread: false);

    private static SettingsSaveResult Save(AppSettings settings, bool replaceUnread)
    {
        if (settings is null)
            return SettingsSaveResult.Failure(new ArgumentNullException(nameof(settings)));

        lock (SaveGate)
        {
            if (_unread && !replaceUnread)
                return SettingsSaveResult.Failure(new SettingsFileUnreadException());

            settings = Normalize(settings);
            var directory = Path.GetDirectoryName(SettingsPath)!;
            var tempPath = Path.Combine(
                directory,
                $".{Path.GetFileName(SettingsPath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                Directory.CreateDirectory(directory);
                using var documentLock = AcquireDocumentLock();

                var values = ToValues(settings);
                var json = (ReferenceEquals(settings, _current) ? KeepOtherChanges(values) : values)
                    .ToJsonString(SettingsJsonContext.Default.Options);
                using (var stream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 16 * 1024,
                    FileOptions.WriteThrough))
                using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                Storage.AtomicSnapshot.Publish(tempPath, SettingsPath);
                _unread = false;

                _current = settings;
                _unchanged = values;
                return SettingsSaveResult.Success();
            }
            catch (Exception ex) when (IsExpectedSaveFailure(ex))
            {
                TryDeleteTemporaryFile(tempPath);
                return SettingsSaveResult.Failure(ex);
            }
        }
    }

    /// <summary>Current를 직접 수정한 뒤 저장할 때 쓰는 축약형.</summary>
    public static SettingsSaveResult Save() => Save(Current);

    /// <summary>Atomically restore defaults; a failed write preserves the current settings.</summary>
    /// <remarks>The only save that may replace a file that could not be read at startup.</remarks>
    public static SettingsSaveResult ResetToDefaults() => Save(new AppSettings(), replaceUnread: true);

    // Zero means that the user has not chosen a size and the default applies.
    private static int ChosenSize(int value, int minimum, int maximum) =>
        value <= 0 ? 0 : Math.Clamp(value, minimum, maximum);

    internal static void ResetForTests() => _current = null;

    private static AppSettings Adopt(AppSettings settings)
    {
        _unchanged = ToValues(settings);
        return _current = settings;
    }

    private static JsonObject ToValues(AppSettings settings) =>
        JsonSerializer.SerializeToNode(settings, SettingsJsonContext.Default.AppSettings)!.AsObject();

    /// <summary>Takes from disk every value this process has not changed since it last read or saved.</summary>
    private static JsonObject KeepOtherChanges(JsonObject values)
    {
        if (_unchanged is not { } unchanged) return values;
        JsonObject saved;
        try
        {
            // A file that is there but cannot be read fails this save and stays as it is.
            if (ReadFile() is not { } text) return values;
            using var document = JsonDocument.Parse(text);
            if (JsonSerializer.Deserialize(document, SettingsJsonContext.Default.AppSettings) is not { } other)
                return values;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.TerminalCursorPreferenceVersion), out _))
                other.TerminalCursorPreferenceVersion = 0;
            saved = ToValues(Normalize(other, document.RootElement));
        }
        catch (JsonException)
        {
            return values; // A damaged file holds nothing to keep.
        }

        bool Changed(string name) => !JsonNode.DeepEquals(values[name], unchanged[name]);
        var merged = new JsonObject();
        foreach (var (name, value) in values)
            merged[name] = (Changed(name) ? value : saved[name])?.DeepClone();

        // Each window alone can give a free key to a different pane action. The key set here stays,
        // as the later save does for one value, and the action of the other window loses it. This
        // window then shows what the file holds and what the next start reads.
        string[] shortcuts =
        [
            nameof(AppSettings.SplitPaneShortcut), nameof(AppSettings.MergePaneShortcut),
            nameof(AppSettings.SplitPaneDownShortcut), nameof(AppSettings.AcceptInlineSuggestionShortcut),
        ];
        foreach (var kept in shortcuts.Where(name => !Changed(name)))
        {
            if (shortcuts.Any(name => Changed(name) && values[name]?.GetValue<string>() is { Length: > 0 } key &&
                                      key == merged[kept]?.GetValue<string>()))
                merged[kept] = "";
        }
        // Whatever else the combined values break is put right as the next start would do it.
        return ToValues(Normalize(merged.Deserialize(SettingsJsonContext.Default.AppSettings)!));
    }

    // Held from reading the newest file until it is replaced, also against other processes.
    private static FileStream AcquireDocumentLock()
    {
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(SettingsPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (IOException) when (wait.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(10);
            }
        }
    }

    private static void NormalizePaneShortcuts(AppSettings settings, JsonElement? source)
    {
        // Reserve explicit keys first. Older files may use the new down shortcut for either original action.
        var used = new HashSet<string>();
        string? Reserve(string name, string value)
        {
            if (source is { } json && !json.TryGetProperty(name, out _)) return null;
            if (value == "") return "";
            if (!PaneShortcut.TryParse(value, out var shortcut)) return null;
            if (name == nameof(settings.AcceptInlineSuggestionShortcut) && !shortcut.CanAcceptSuggestion) return null;
            var key = shortcut.ToString();
            return used.Add(key) ? key : "";
        }

        string DefaultIfFree(string key) => used.Add(key) ? key : "";

        var right = Reserve(nameof(settings.SplitPaneShortcut), settings.SplitPaneShortcut);
        var merge = Reserve(nameof(settings.MergePaneShortcut), settings.MergePaneShortcut);
        var down = Reserve(nameof(settings.SplitPaneDownShortcut), settings.SplitPaneDownShortcut);
        var accept = Reserve(nameof(settings.AcceptInlineSuggestionShortcut), settings.AcceptInlineSuggestionShortcut);
        settings.SplitPaneShortcut = right ?? DefaultIfFree(PaneShortcut.DefaultSplit);
        settings.MergePaneShortcut = merge ?? DefaultIfFree(PaneShortcut.DefaultMerge);
        settings.SplitPaneDownShortcut = down ?? DefaultIfFree(PaneShortcut.DefaultSplitDown);
        settings.AcceptInlineSuggestionShortcut = string.IsNullOrEmpty(accept)
            ? DefaultIfFree(PaneShortcut.DefaultAcceptSuggestion) : accept;
    }

    private static AppSettings Normalize(AppSettings settings, JsonElement? source = null)
    {
        settings.Theme = string.IsNullOrWhiteSpace(settings.Theme) || settings.Theme.Length > 64
            ? "Dark"
            : ThemeCatalog.MigrateApplicationName(settings.Theme.Trim());
        settings.Language = string.Equals(settings.Language, "en", StringComparison.OrdinalIgnoreCase)
            ? "en"
            : string.Equals(settings.Language, "ko", StringComparison.OrdinalIgnoreCase) ? "ko" : AppSettings.DefaultLanguage;
        settings.TerminalFontFamily = string.IsNullOrWhiteSpace(settings.TerminalFontFamily)
            ? "Cascadia Mono"
            : settings.TerminalFontFamily.Trim()[..Math.Min(settings.TerminalFontFamily.Trim().Length, 128)];
        settings.TerminalFontSize = Math.Clamp(settings.TerminalFontSize, 8, 32);
        settings.TerminalTheme = ThemeCatalog.NormalizeTerminalId(settings.TerminalTheme);
        var cursorStyle = settings.TerminalCursorStyle?.ToLowerInvariant();
        if (settings.TerminalCursorPreferenceVersion < 1 && cursorStyle == "underline")
            cursorStyle = "bar";
        settings.TerminalCursorPreferenceVersion = 1;
        settings.TerminalCursorStyle = cursorStyle switch
        {
            "block" => "block",
            "underline" => "underline",
            _ => "bar",
        };
        settings.TerminalEncoding = settings.TerminalEncoding?.Trim().ToUpperInvariant() switch
        {
            "EUC-KR" => "EUC-KR",
            "CP949" => "CP949",
            "ISO-8859-1" => "ISO-8859-1",
            _ => "UTF-8",
        };
        settings.TerminalScrollbackLines = Math.Clamp(settings.TerminalScrollbackLines, 100, 50_000);
        settings.TerminalLongPasteLines = Math.Clamp(settings.TerminalLongPasteLines, 2, 10_000);
        settings.TerminalLongPasteCharacters = Math.Clamp(settings.TerminalLongPasteCharacters, 100, 1_000_000);
        NormalizePaneShortcuts(settings, source);
        settings.DefaultSshPort = Math.Clamp(settings.DefaultSshPort, 1, 65_535);
        settings.DefaultKeepAliveSeconds = Math.Clamp(settings.DefaultKeepAliveSeconds, 0, 3_600);
        settings.SftpRetryCount = Math.Clamp(settings.SftpRetryCount, 0, 10);
        settings.SftpTransferWorkers = Math.Clamp(settings.SftpTransferWorkers, 1, 4);
        settings.ExternalEditorExecutable = settings.ExternalEditorExecutable?.Trim() ?? "";
        settings.ExternalEditorArguments = string.IsNullOrWhiteSpace(settings.ExternalEditorArguments)
            ? "{file}" : settings.ExternalEditorArguments;
        settings.VllmServer = settings.VllmServer?.Trim() ?? "";
        settings.VllmModel = settings.VllmModel?.Trim() ?? "";
        settings.SftpVerificationMode = settings.SftpVerificationMode?.ToLowerInvariant() switch
        {
            "sizeonly" => "SizeOnly",
            _ => "Sha256",
        };
        settings.SftpConflictPolicy = settings.SftpConflictPolicy?.ToLowerInvariant() switch
        {
            "overwrite" => "Overwrite",
            "skip" => "Skip",
            "rename" => "Rename",
            "neweronly" => "NewerOnly",
            _ => "Ask",
        };
        settings.LastAuthMethod = settings.LastAuthMethod?.ToLowerInvariant() switch
        {
            "publickey" => "PublicKey",
            "agent" => "Agent",
            "keyboardinteractive" => "KeyboardInteractive",
            _ => "Password",
        };
        settings.HistoryRetentionDays = Math.Clamp(settings.HistoryRetentionDays, 1, 365);
        settings.MainWindowWidth = ChosenSize(settings.MainWindowWidth, 720, 7_680);
        settings.MainWindowHeight = ChosenSize(settings.MainWindowHeight, 480, 4_320);
        settings.RightPanelWidth = ChosenSize(settings.RightPanelWidth, 400, 800);
        // Unknown or hand-edited values fall back to the default page.
        if (settings.RightPanelKind is not ("Files" or "Commands"))
            settings.RightPanelKind = "";
        settings.RecentPrivateKeyPaths = NormalizeList(settings.RecentPrivateKeyPaths, 12, 2_048);
        settings.RecentConnectionTags = NormalizeList(settings.RecentConnectionTags, 20, 32);
        return settings;
    }

    private static List<string> NormalizeList(IEnumerable<string>? values, int limit, int maxLength) =>
        values?.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Where(value => value.Length <= maxLength && !value.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList()
        ?? [];

    // Null when there is no file. Another program, such as a backup or virus scanner, may hold
    // the file for a moment, so a read that fails is repeated for about 0.8 seconds. The read
    // itself tells a missing file from an unreadable one: File.Exists is also false for a file
    // that is there but cannot be reached.
    private static string? ReadFile()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllText(SettingsPath);
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(25 << attempt);
            }
        }
    }

    private static bool IsExpectedSaveFailure(Exception exception) => exception is
        IOException or
        UnauthorizedAccessException or
        System.Security.SecurityException or
        JsonException or
        NotSupportedException;

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original failure is more useful to the caller. A uniquely named temp
            // file is harmless and may be cleaned up by the user or a later maintenance pass.
        }
    }
}
