using System.Text.Json;

namespace sutty.Setting;

/// <summary>
/// One restorable tab. SSH entries retain only an opaque Saved Host id; connection
/// secrets and ad-hoc host details are deliberately excluded from this schema.
/// </summary>
public sealed class WorkspaceTabState
{
    public string Kind { get; set; } = WorkspaceTabKinds.LocalTerminal;
    public string SavedHostId { get; set; } = "";
    public string LocalShell { get; set; } = WorkspaceLocalShells.PowerShell;
}

public static class WorkspaceTabKinds
{
    public const string LocalTerminal = "LocalTerminal";
    public const string SavedHost = "SavedHost";
}

public static class WorkspaceLocalShells
{
    public const string PowerShell = "PowerShell";
    public const string CommandPrompt = "CommandPrompt";
}

/// <summary>A bounded snapshot of the tabs that were open when Sutty last ran.</summary>
public sealed class WorkspaceSnapshot
{
    public int Version { get; set; } = 1;
    public List<WorkspaceTabState> Tabs { get; set; } = [];
    public int SelectedIndex { get; set; } = -1;
    public DateTimeOffset SavedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public readonly record struct WorkspaceSaveResult(bool Succeeded, Exception? Error)
{
    public static WorkspaceSaveResult Success() => new(true, null);
    public static WorkspaceSaveResult Failure(Exception error) => new(false, error);
}

/// <summary>
/// Stores the last workspace in a small atomic JSON document under LocalAppData.
/// The store is intentionally independent from settings.json because tab changes are
/// more frequent than preference changes and must never carry credentials.
/// </summary>
public static class WorkspaceStateStore
{
    private const int MaximumTabs = 16;
    private static readonly object SaveGate = new();

    internal static string? PathOverride { get; set; }

    // The file is there but could not be read, so the tabs of the last run are not known here.
    private static bool _unread;
    // Those tabs, once a later save could read them. They were never opened in this run, so each
    // save keeps them behind the open ones and the next run offers them again.
    private static List<WorkspaceTabState> _missed = [];

    public static string WorkspacePath => PathOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "sutty", "workspace.json");

    public static bool RequiresConfirmation(WorkspaceSnapshot snapshot, bool confirmLocalRestore) =>
        confirmLocalRestore || snapshot.Tabs.Any(tab => tab.Kind == WorkspaceTabKinds.SavedHost);

    public static WorkspaceSnapshot Load()
    {
        lock (SaveGate)
        {
            _missed = [];
            _unread = !TryRead(retries: 5, out var snapshot, out _);
            return snapshot;
        }
    }

    /// <summary>
    /// False when the file is there but cannot be read now. A missing or damaged file holds
    /// nothing to keep and reads as empty. File.Exists is not asked, because it also answers no
    /// when access is denied.
    /// </summary>
    private static bool TryRead(int retries, out WorkspaceSnapshot snapshot, out Exception? failure)
    {
        snapshot = new WorkspaceSnapshot();
        failure = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                snapshot = Normalize(JsonSerializer.Deserialize(
                    File.ReadAllText(WorkspacePath), SettingsJsonContext.Default.WorkspaceSnapshot));
                return true;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or
                                          JsonException or NotSupportedException)
            {
                return true;
            }
            catch (IOException) when (attempt < retries)
            {
                // A backup or virus scanner can hold the file for a moment.
                Thread.Sleep(25 << attempt);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                          System.Security.SecurityException)
            {
                failure = error;
                return false;
            }
        }
    }

    // The open tabs first. A missed tab that the user has opened again meanwhile is not kept twice.
    private static WorkspaceSnapshot WithMissedTabs(WorkspaceSnapshot snapshot)
    {
        if (_missed.Count == 0) return snapshot;
        var open = snapshot.Tabs.Select(Key).ToList();
        return Normalize(new WorkspaceSnapshot
        {
            Tabs = [.. snapshot.Tabs, .. _missed.Where(tab => !open.Remove(Key(tab)))],
            SelectedIndex = snapshot.SelectedIndex,
            SavedAtUtc = snapshot.SavedAtUtc,
        });

        static (string, string, string) Key(WorkspaceTabState tab) => (tab.Kind, tab.SavedHostId, tab.LocalShell);
    }

    public static WorkspaceSaveResult Save(WorkspaceSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (SaveGate)
        {
            if (_unread)
            {
                // Saves follow tab changes on the UI thread, so look once and leave the rest to the next one.
                if (!TryRead(retries: 0, out var missed, out var failure))
                    return WorkspaceSaveResult.Failure(new IOException(
                        "The workspace file still cannot be read and was left unchanged.", failure));
                _missed = missed.Tabs;
                _unread = false;
            }
            var normalized = WithMissedTabs(Normalize(snapshot));
            var directory = Path.GetDirectoryName(WorkspacePath)!;
            var temporaryPath = Path.Combine(
                directory,
                $".{Path.GetFileName(WorkspacePath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                Directory.CreateDirectory(directory);
                var json = JsonSerializer.Serialize(
                    normalized,
                    SettingsJsonContext.Default.WorkspaceSnapshot);
                using (var stream = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    16 * 1024,
                    FileOptions.WriteThrough))
                using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                Storage.AtomicSnapshot.Publish(temporaryPath, WorkspacePath);
                return WorkspaceSaveResult.Success();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                          System.Security.SecurityException or JsonException or
                                          NotSupportedException)
            {
                TryDelete(temporaryPath);
                return WorkspaceSaveResult.Failure(error);
            }
        }
    }

    public static WorkspaceSaveResult Clear()
    {
        lock (SaveGate)
        {
            try
            {
                try { File.Delete(WorkspacePath); }
                catch (DirectoryNotFoundException) { }
                _unread = false;
                _missed = [];
                return WorkspaceSaveResult.Success();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                          System.Security.SecurityException)
            {
                return WorkspaceSaveResult.Failure(error);
            }
        }
    }

    private static WorkspaceSnapshot Normalize(WorkspaceSnapshot? snapshot)
    {
        var tabs = new List<WorkspaceTabState>(MaximumTabs);
        foreach (var tab in snapshot?.Tabs ?? [])
        {
            if (tabs.Count >= MaximumTabs || tab is null)
                break;

            var kind = tab.Kind switch
            {
                var value when string.Equals(
                    value,
                    WorkspaceTabKinds.LocalTerminal,
                    StringComparison.OrdinalIgnoreCase) => WorkspaceTabKinds.LocalTerminal,
                var value when string.Equals(
                    value,
                    WorkspaceTabKinds.SavedHost,
                    StringComparison.OrdinalIgnoreCase) => WorkspaceTabKinds.SavedHost,
                _ => "",
            };
            if (kind.Length == 0)
                continue;
            var savedHostId = NormalizeSavedHostId(tab.SavedHostId);
            if (kind == WorkspaceTabKinds.SavedHost && savedHostId.Length == 0)
                continue;

            tabs.Add(new WorkspaceTabState
            {
                Kind = kind,
                SavedHostId = kind == WorkspaceTabKinds.SavedHost ? savedHostId : "",
                LocalShell = kind == WorkspaceTabKinds.LocalTerminal
                    ? NormalizeLocalShell(tab.LocalShell)
                    : "",
            });
        }

        var selectedIndex = tabs.Count == 0
            ? -1
            : Math.Clamp(snapshot?.SelectedIndex ?? 0, 0, tabs.Count - 1);
        var savedAt = snapshot?.SavedAtUtc ?? default;
        if (savedAt == default || savedAt > DateTimeOffset.UtcNow.AddMinutes(5))
            savedAt = DateTimeOffset.UtcNow;

        return new WorkspaceSnapshot
        {
            Version = 1,
            Tabs = tabs,
            SelectedIndex = selectedIndex,
            SavedAtUtc = savedAt,
        };
    }

    private static string NormalizeSavedHostId(string? value)
    {
        var normalized = value?.Trim() ?? "";
        return normalized.Length is > 0 and <= 128 &&
               normalized.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? normalized
            : "";
    }

    private static string NormalizeLocalShell(string? value) =>
        string.Equals(value, WorkspaceLocalShells.CommandPrompt, StringComparison.OrdinalIgnoreCase)
            ? WorkspaceLocalShells.CommandPrompt
            : WorkspaceLocalShells.PowerShell;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A uniquely named temporary file is harmless; preserve the original failure.
        }
    }
}
