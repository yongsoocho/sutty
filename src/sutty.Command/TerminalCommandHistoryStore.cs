using Microsoft.Data.Sqlite;

namespace sutty.Command;

/// <summary>
/// DRAFT for #300 (not approved for release). Commands that a terminal's own shell reported as
/// successful, kept per scope for inline suggestions at level 2. Nothing is written at level 0
/// or 1, and the database file is not opened until the first call.
/// A scope is one local shell kind, or one remote server and account. Scopes never mix.
/// </summary>
public static class TerminalCommandHistoryStore
{
    public const int MaxCommandLength = 200;
    public const int MaxScopeLength = 200;
    public const int MaxPerScope = 200;
    public const int MaxTotal = 5_000;

    private static readonly object Gate = new();

    private static SqliteConnection Open()
    {
        var connection = Db.Open();
        using var create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE IF NOT EXISTS terminal_command_history (
                scope            TEXT    NOT NULL,
                command          TEXT    NOT NULL,
                success_count    INTEGER NOT NULL DEFAULT 1,
                last_success_utc TEXT    NOT NULL,
                PRIMARY KEY (scope, command)
            ) WITHOUT ROWID;
            """;
        create.ExecuteNonQuery();
        return connection;
    }

    /// <summary>
    /// The page already filtered secrets and destructive commands. This is the store's own
    /// bound on what it accepts from a web message: one short line of printable ASCII.
    /// </summary>
    public static bool IsStorable(string? scope, string? command) =>
        scope is { Length: > 0 and <= MaxScopeLength } &&
        command is { Length: >= 3 and <= MaxCommandLength } &&
        command[0] != ' ' && command[^1] != ' ' &&
        !command.AsSpan().ContainsAnyExceptInRange(' ', '~');

    /// <summary>Most often successful first, then most recently. Also trims the scope to its limit.</summary>
    public static List<string> Load(string scope)
    {
        var result = new List<string>();
        if (scope is not { Length: > 0 and <= MaxScopeLength }) return result;
        lock (Gate)
        {
            using var connection = Open();
            using (var trim = connection.CreateCommand())
            {
                trim.CommandText = """
                    DELETE FROM terminal_command_history
                    WHERE scope = $scope AND command NOT IN (
                        SELECT command FROM terminal_command_history WHERE scope = $scope
                        ORDER BY success_count DESC, last_success_utc DESC LIMIT $limit);
                    DELETE FROM terminal_command_history
                    WHERE (SELECT COUNT(*) FROM terminal_command_history) > $total
                      AND (scope, command) NOT IN (
                        SELECT scope, command FROM terminal_command_history
                        ORDER BY last_success_utc DESC LIMIT $total);
                    """;
                trim.Parameters.AddWithValue("$scope", scope);
                trim.Parameters.AddWithValue("$limit", MaxPerScope);
                trim.Parameters.AddWithValue("$total", MaxTotal);
                trim.ExecuteNonQuery();
            }

            using var select = connection.CreateCommand();
            select.CommandText = """
                SELECT command FROM terminal_command_history WHERE scope = $scope
                ORDER BY success_count DESC, last_success_utc DESC LIMIT $limit
                """;
            select.Parameters.AddWithValue("$scope", scope);
            select.Parameters.AddWithValue("$limit", MaxPerScope);
            using var reader = select.ExecuteReader();
            while (reader.Read()) result.Add(reader.GetString(0));
        }
        return result;
    }

    /// <summary>One row per command: a repeat raises its count and time. False when nothing was stored.</summary>
    public static bool RecordSuccess(string scope, string command)
    {
        if (!IsStorable(scope, command)) return false;
        lock (Gate)
        {
            using var connection = Open();
            using var upsert = connection.CreateCommand();
            upsert.CommandText = """
                INSERT INTO terminal_command_history(scope, command, success_count, last_success_utc)
                VALUES ($scope, $command, 1, $now)
                ON CONFLICT(scope, command) DO UPDATE SET
                    success_count = success_count + 1, last_success_utc = excluded.last_success_utc
                """;
            upsert.Parameters.AddWithValue("$scope", scope);
            upsert.Parameters.AddWithValue("$command", command);
            // Fixed-width UTC text, so that text order is time order.
            upsert.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"));
            upsert.ExecuteNonQuery();
        }
        return true;
    }

    /// <summary>
    /// Removes every learned command. Saved Hosts, saved Commands and the shells' own history
    /// files are other data and are not touched. Returns the number of rows removed.
    /// </summary>
    public static int Clear()
    {
        lock (Gate)
        {
            using var connection = Open();
            using var delete = connection.CreateCommand();
            delete.CommandText = "DELETE FROM terminal_command_history";
            return delete.ExecuteNonQuery();
        }
    }
}
