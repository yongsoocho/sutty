using Microsoft.Data.Sqlite;

namespace sutty.Command;

/// <summary>
/// %LOCALAPPDATA%\sutty\sutty.db (SQLite)에 명령어 playbook을 저장한다.
/// 설정(단일 객체)은 JSON, 행이 늘어나는 명령어 목록은 SQLite — 용도에 맞게 분리.
/// </summary>
public static class CommandStore
{
    private static readonly object Gate = new();
    private static bool _initialized;

    /// <summary>Raised after a command template or its usage ordering changes.</summary>
    public static event EventHandler? Changed;

    private static SqliteConnection Open() => Db.Open();

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized) return;

            using var conn = Open();
            using (var create = conn.CreateCommand())
            {
                create.CommandText = """
                    CREATE TABLE IF NOT EXISTS commands (
                        id           INTEGER PRIMARY KEY AUTOINCREMENT,
                        name         TEXT    NOT NULL,
                        command_text TEXT    NOT NULL,
                        usage_count  INTEGER NOT NULL DEFAULT 0,
                        created_at   TEXT    NOT NULL,
                        last_used_at TEXT
                    );
                    CREATE TABLE IF NOT EXISTS linux_command_preferences (
                        id INTEGER PRIMARY KEY CHECK (id < 0),
                        dismissed INTEGER NOT NULL DEFAULT 0,
                        usage_count INTEGER NOT NULL DEFAULT 0
                    );
                    """;
                create.ExecuteNonQuery();
            }

            _initialized = true;
        }
    }

    /// <summary>자주 쓰는 순(usage_count DESC) → 이름순으로 반환.</summary>
    public static List<CommandTemplate> GetAll()
    {
        EnsureInitialized();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, command_text, usage_count, created_at, last_used_at
            FROM commands
            ORDER BY usage_count DESC, name COLLATE NOCASE
            """;

        var result = new List<CommandTemplate>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new CommandTemplate
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                CommandText = reader.GetString(2),
                UsageCount = reader.GetInt32(3),
                CreatedAt = DateTime.Parse(reader.GetString(4)),
                LastUsedAt = reader.IsDBNull(5) ? null : DateTime.Parse(reader.GetString(5)),
            });
        }
        return result;
    }

    // Keep built-ins out of user exports, history and automatic suggestions.
    public static List<CommandTemplate> GetLibrary(bool korean = false)
    {
        var items = GetAll();
        var existing = items.Select(item => item.CommandText.Trim()).ToHashSet(StringComparer.Ordinal);
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, dismissed, usage_count FROM linux_command_preferences";
        var preferences = new Dictionary<long, (bool Dismissed, int Count)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            preferences[reader.GetInt64(0)] = (reader.GetBoolean(1), reader.GetInt32(2));
        foreach (var (id, name, koreanName, text) in LinuxCommands.Templates)
        {
            var preference = preferences.GetValueOrDefault(id);
            if (!preference.Dismissed && existing.Add(text))
                items.Add(new CommandTemplate { Id = id, Name = korean ? koreanName : name, CommandText = text, UsageCount = preference.Count });
        }
        return items.OrderByDescending(item => item.UsageCount).ToList();
    }

    public static CommandTemplate Add(string name, string commandText)
    {
        EnsureInitialized();
        using var conn = Open();
        var id = InsertInternal(conn, name, commandText);
        var template = new CommandTemplate
        {
            Id = id,
            Name = name,
            CommandText = commandText,
            CreatedAt = DateTime.Now,
        };
        NotifyChanged();
        return template;
    }

    public static void Update(long id, string name, string commandText)
    {
        EnsureInitialized();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE commands SET name = $name, command_text = $text WHERE id = $id";
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$text", commandText);
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("The command no longer exists.");
        NotifyChanged();
    }

    private static int _resetVersion;

    public static void Delete(long id) => DeleteWithUndo(id);

    // Snapshot the actual removed row, including its ordering metadata, even if another
    // window edited the command. Only the caller keeps the short-lived undo operation.
    public static Action DeleteWithUndo(long id)
    {
        EnsureInitialized();
        var version = Volatile.Read(ref _resetVersion);
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = id < 0
            ? "INSERT INTO linux_command_preferences(id, dismissed) VALUES ($id, 1) ON CONFLICT(id) DO UPDATE SET dismissed = 1 RETURNING id"
            : "DELETE FROM commands WHERE id = $id RETURNING name, command_text, usage_count, created_at, last_used_at";
        cmd.Parameters.AddWithValue("$id", id);
        object[] values;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidOperationException("The command no longer exists.");
            values = new object[row.FieldCount];
            row.GetValues(values);
        }
        NotifyChanged();

        return () =>
        {
            if (version != Volatile.Read(ref _resetVersion)) return;
            using var db = Open();
            using var restore = db.CreateCommand();
            restore.CommandText = id < 0
                ? "UPDATE linux_command_preferences SET dismissed = 0 WHERE id = $id"
                : "INSERT INTO commands (id, name, command_text, usage_count, created_at, last_used_at) VALUES ($id, $v0, $v1, $v2, $v3, $v4)";
            restore.Parameters.AddWithValue("$id", id);
            if (id >= 0)
                for (var i = 0; i < values.Length; ++i)
                    restore.Parameters.AddWithValue("$v" + i, values[i]);
            restore.ExecuteNonQuery();
            NotifyChanged();
        };
    }

    /// <summary>실행할 때마다 호출 — 다음에 목록 상단으로 올라온다.</summary>
    public static void IncrementUsage(long id)
    {
        EnsureInitialized();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = id < 0
            ? "INSERT INTO linux_command_preferences(id, usage_count) VALUES ($id, 1) ON CONFLICT(id) DO UPDATE SET usage_count = usage_count + 1"
            : "UPDATE commands SET usage_count = usage_count + 1, last_used_at = $now WHERE id = $id";
        if (id >= 0) cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("o"));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        NotifyChanged();
    }

    private static long InsertInternal(SqliteConnection conn, string name, string commandText)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO commands (name, command_text, created_at) VALUES ($name, $text, $now);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$text", commandText);
        cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("o"));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    internal static void NotifyDatabaseReset()
    {
        Interlocked.Increment(ref _resetVersion);
        NotifyChanged();
    }

    private static void NotifyChanged()
    {
        if (Changed is not { } callbacks)
            return;
        foreach (EventHandler callback in callbacks.GetInvocationList())
        {
            try
            {
                callback(null, EventArgs.Empty);
            }
            catch (Exception error)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Command change observer failed: {error.GetType().Name}");
            }
        }
    }
}
