using Microsoft.Data.Sqlite;
using sutty.Command;
using sutty.Core.Plugins;

internal static class DatabaseResetSelfTests
{
    public static void Run(Action<bool, string> assert, string scratch)
    {
        assert(string.Equals(Path.GetFullPath(Db.PathOverride!), Path.Combine(Path.GetFullPath(scratch), "sutty.db"),
                StringComparison.OrdinalIgnoreCase), "database reset fixture is confined to temporary storage");
        var keepFile = Path.Combine(scratch, "settings-reset-sentinel.json");
        File.WriteAllText(keepFile, "keep separate settings and recovery files");
        var oldCommand = CommandStore.Add("Before reset", "echo before");
        HostProfileStore.Save(new HostProfileDraft { DisplayName = "Reset fixture", Host = "reset.example" });
        HostHistoryStore.Append("Reset fixture", "reset.example");
        HostHistoryStore.SetPinned("reset.example", "Reset fixture", true);
        Execute("""
            CREATE TABLE "reset ""quoted" (id INTEGER PRIMARY KEY, payload TEXT);
            INSERT INTO "reset ""quoted" VALUES (1, 'fixture');
            CREATE TRIGGER reset_failure BEFORE DELETE ON host_profiles
                BEGIN SELECT RAISE(ABORT, 'fixture reset failure'); END;
            """);

        var usage = DatabaseUsage.Read();
        Execute("UPDATE commands SET command_text = hex(zeroblob(32768)) WHERE name = 'Before reset'");
        CommandLauncherStore.EnsureInitialized();
        var initialized = DatabaseUsage.Read();
        assert(initialized.Launcher > 0 && initialized.Commands > usage.Commands &&
               initialized.Hosts == usage.Hosts, "command growth and launcher pages counted separately from hosts");
        assert(initialized.Total == new FileInfo(Db.PathOverride!).Length && usage.Hosts > 0 &&
               usage.History > 0 && usage.Commands > 0 && usage.Other > 0,
               "SQLite pages include each feature and database overhead");
        var beforeFailure = Counts();
        var migrationMarkers = MigrationMarkers();
        assert(migrationMarkers.Count > 0, "reset fixture includes completed migration metadata");
        var commandEvents = 0;
        var launcherEvents = 0;
        EventHandler commandChanged = (_, _) => commandEvents++;
        EventHandler launcherChanged = (_, _) => launcherEvents++;
        CommandStore.Changed += commandChanged;
        CommandLauncherStore.Changed += launcherChanged;
        try
        {
            var rejected = false;
            try { LocalDatabaseMaintenance.Reset(); }
            catch (SqliteException) { rejected = true; }
            assert(rejected && SameCounts(beforeFailure, Counts()),
                "database reset failure rolls back every earlier table delete");
            assert(commandEvents == 0 && launcherEvents == 0, "failed database reset emits no store change");
            Execute("DROP TRIGGER reset_failure");
            var beforeSchema = Schema();

            LocalDatabaseMaintenance.Reset();
            var cleared = DatabaseUsage.Read();
            assert(cleared.Commands < initialized.Commands && cleared.Free > initialized.Free,
                "reset releases command overflow pages for reuse");
            assert(Counts().All(entry => entry.Value == 0), "database reset empties every user-data table");
            assert(migrationMarkers.SequenceEqual(MigrationMarkers()), "database reset preserves completed migration markers");
            assert(beforeSchema.SequenceEqual(Schema()), "database reset preserves schema and indexes");
            assert(commandEvents == 1 && launcherEvents == 1, "database reset refreshes both command store observers");
            assert(File.ReadAllText(keepFile) == "keep separate settings and recovery files",
                "database reset leaves unrelated files intact");
            assert(CommandStore.GetAll().Count == 0 && HostProfileStore.GetAll().Count == 0 &&
                   HostHistoryStore.GetRecent().Count == 0 &&
                   CommandLauncherStore.GetRecentHistory().Count == 0,
                "existing initialized repositories remain usable after reset");

            var afterCommand = CommandStore.Add("After reset", "echo after");
            assert(afterCommand.Id > oldCommand.Id, "database reset cannot reuse stale command identifiers");
            HostHistoryStore.Append("New activity", "after-reset.example");
            assert(HostHistoryStore.GetRecent().Count == 1, "new runtime activity can be recorded after reset");
            assert(migrationMarkers.SequenceEqual(MigrationMarkers()), "new activity cannot reactivate legacy migrations after reset");
            LocalDatabaseMaintenance.Reset();
            LocalDatabaseMaintenance.Reset();
            assert(Counts().All(entry => entry.Value == 0), "repeated and empty database resets succeed");
        }
        finally
        {
            CommandStore.Changed -= commandChanged;
            CommandLauncherStore.Changed -= launcherChanged;
        }
        var categories = new[]
        {
            (LocalDataCategory.Hosts, new[] { "host_profiles", "host_pins", "personal_host_routes", "command_launcher_favorites" }),
            (LocalDataCategory.History, new[] { "connection_log" }),
            (LocalDataCategory.Commands, new[] { "commands", "linux_command_preferences" }),
            (LocalDataCategory.Launcher, new[] { "command_launcher_history" })
        };
        foreach (var (category, tables) in categories)
        {
            HostProfileStore.Save(new HostProfileDraft { DisplayName = "Fixture", Host = "fixture.example" });
            HostHistoryStore.Append("Fixture", "fixture.example");
            CommandStore.Add("Fixture", "echo fixture");
            Execute("INSERT INTO command_launcher_history(display_name,command_text,launch_kind,launched_at_utc,outcome) VALUES ('fixture','fixture','local','2026-01-01','ok')");
            var expected = Counts();
            assert(expected[tables[0]] > 0, "category fixture has data");
            foreach (var table in tables)
                if (expected.ContainsKey(table)) expected[table] = 0;
            LocalDatabaseMaintenance.DeleteCategory(category);
            assert(SameCounts(expected, Counts()) && migrationMarkers.SequenceEqual(MigrationMarkers()),
                $"only {category} rows deleted");
            LocalDatabaseMaintenance.Reset();
        }
        var header = new ChatHeader("one", "첫 질문", AiProvider.Ollama, "");
        var image = new AiAttachment("capture.png", [137,80,78,71,13,10,26,10,1]);
        var id = ChatStore.Append(header, true, header.Title, "local", [image]);
        ChatStore.Answer(id, new AiReply("답변", 3, 4));
        ChatStore.Append(header, false, "다음 질문", "local", []);
        var turns = ChatStore.Load(header.Id);
        assert(ChatStore.List().Single() == header && turns.Count == 2 && turns[0].Reply?.Text == "답변" &&
               turns[1].Reply == null && ChatStore.Image(id, 0).SequenceEqual(image.Bytes.ToArray()),
               "chat title, turns, interrupted request and image round trip");
        assert(DatabaseUsage.Read().Chats > 0, "chat storage counted");
        ChatStore.Append(header with { Id = "two" }, true, "second", "local", []);
        ChatStore.Delete(header.Id);
        assert(ChatStore.List().Single().Id == "two" && Counts()["ai_images"] == 0, "chat deletion isolated");
        LocalDatabaseMaintenance.DeleteCategory(LocalDataCategory.Chats);
        assert(ChatStore.List().Count == 0 && Counts()["ai_turns"] == 0, "chat category cleared");
        LocalDatabaseMaintenance.Reset();
        var scope = AssistantKeys.Scope(AiProvider.OpenAi, "", "model-a");
        var alternate = AssistantKeys.Scope(AiProvider.OpenAi, "", "model-b");
        assert(AssistantKeys.Scope(AiProvider.OpenAi, "", "  ") == "" &&
               AssistantKeys.Scope(AiProvider.Ollama, "", "model-a") == "" &&
               AssistantKeys.Scope(AiProvider.OpenAi, "", " model-a ") == scope &&
               AssistantKeys.Scope(AiProvider.OpenAi, "", "Model-A") != scope &&
               scope != AiProvider.OpenAi.ToString(), "explicit model identity, no provider-only fallback");
        var marker = Guid.NewGuid().ToString("N");
        AssistantKeys.Set(scope, marker, false);
        assert(AssistantKeys.Get(scope) == (marker, false) &&
            AssistantKeys.Get(alternate).Key == "" &&
            AssistantKeys.Get(AssistantKeys.Scope(AiProvider.Claude, "", "model-a")).Key == "",
            "memory keys separated across providers and models");
        var endpoint = AssistantKeys.Scope(AiProvider.Vllm, "localhost:8000/team/v1/", "model-a");
        assert(endpoint == AssistantKeys.Scope(AiProvider.Vllm, "http://localhost:8000/team", "model-a") &&
               endpoint != AssistantKeys.Scope(AiProvider.Vllm, "localhost:8001/team", "model-a") &&
               endpoint != AssistantKeys.Scope(AiProvider.Vllm, "localhost:8000/other", "model-a") &&
               endpoint != AssistantKeys.Scope(AiProvider.Vllm, "https://localhost:8000/team", "model-a") &&
               endpoint != AssistantKeys.Scope(AiProvider.Vllm, "localhost:8000/team", "model-b"),
               "normalize endpoint and separate scheme, port, path and model");
        AssistantKeys.Forget();
        assert(AssistantKeys.Get(scope).Key == "", "memory keys do not survive cache clearing");
        AssistantKeys.Set(scope, marker, true);
        AssistantKeys.Forget();
        assert(AssistantKeys.Get(scope) == (marker, true), "protected local key round trip");
        using (var connection = Db.Open())
        using (var query = connection.CreateCommand())
        {
            query.CommandText = "SELECT secret FROM ai_keys";
            var stored = (byte[])query.ExecuteScalar()!;
            assert(stored.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(marker)) < 0, "no plaintext key in blob");
        }
        var second = Guid.NewGuid().ToString("N");
        var replacement = Guid.NewGuid().ToString("N");
        AssistantKeys.Set(alternate, second, true);
        AssistantKeys.Set(scope, replacement, true);
        AssistantKeys.Forget();
        assert(Counts()["ai_keys"] == 2 && AssistantKeys.Get(scope) == (replacement, true) &&
               AssistantKeys.Get(alternate) == (second, true) && AssistantKeys.Get(endpoint).Key == "",
               "restart restores one current key per model and never borrows another model's key");
        // Use a separate connection to simulate another window removing the persisted keys.
        Execute("DELETE FROM ai_keys");
        assert(AssistantKeys.Get(scope) == ("", false) && AssistantKeys.Get(alternate) == ("", false),
               "previous reads do not hide a deletion by another process");
        AssistantKeys.Set(scope, marker, true);
        AssistantKeys.Set(scope, marker, false);
        assert(Counts()["ai_keys"] == 0 && AssistantKeys.Get(scope).Key == marker, "memory switch removes saved copy");
        AssistantKeys.Set(alternate, second, true);
        var queuedRevision = ChatStore.Revision;
        LocalDatabaseMaintenance.DeleteCategory(LocalDataCategory.Chats);
        bool cancelled = false;
        try { ChatStore.Append(header, true, header.Title, "local", [image], queuedRevision); }
        catch (OperationCanceledException) { cancelled = true; }
        assert(cancelled && ChatStore.List().Count == 0 && Counts()["ai_images"] == 0,
            "a queued first post cannot restore cleared chats");
        assert(AssistantKeys.Get(scope) == (marker, false) && AssistantKeys.Get(alternate) == (second, true),
            "deleting chats keeps per-model keys");
        LocalDatabaseMaintenance.Reset();
        assert(AssistantKeys.Get(scope).Key == "" && AssistantKeys.Get(alternate).Key == "", "reset clears key cache and disk");
        Console.WriteLine("Temporary SQLite reset, rollback, schema preservation, and observer tests passed.");
    }

    private static void Execute(string sql)
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static Dictionary<string, long> Counts()
    {
        using var connection = Db.Open();
        using var inventory = connection.CreateCommand();
        inventory.CommandText = "SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT GLOB 'sqlite_*' AND name <> 'storage_migrations' ORDER BY name";
        var tables = new List<string>();
        using (var reader = inventory.ExecuteReader())
            while (reader.Read()) tables.Add(reader.GetString(0));
        var counts = new Dictionary<string, long>();
        foreach (var table in tables)
        {
            using var count = connection.CreateCommand();
            count.CommandText = "SELECT COUNT(*) FROM \"" + table.Replace("\"", "\"\"") + "\"";
            counts[table] = Convert.ToInt64(count.ExecuteScalar());
        }
        return counts;
    }

    private static List<string> Schema()
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type || ':' || name || ':' || COALESCE(sql, '') FROM sqlite_schema ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var entries = new List<string>();
        while (reader.Read()) entries.Add(reader.GetString(0));
        return entries;
    }

    private static List<string> MigrationMarkers()
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id || ':' || applied_at_utc FROM storage_migrations ORDER BY id";
        using var reader = command.ExecuteReader();
        var entries = new List<string>();
        while (reader.Read()) entries.Add(reader.GetString(0));
        return entries;
    }

    private static bool SameCounts(Dictionary<string, long> first, Dictionary<string, long> second) =>
        first.Count == second.Count && first.All(pair => second.TryGetValue(pair.Key, out var count) && count == pair.Value);
}
