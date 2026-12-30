using sutty.Command;

// DRAFT for #300. Written without a Windows build at hand: NOT RUN yet.
internal static class TerminalCommandHistorySelfTests
{
    public static void Run(Action<bool, string> assert)
    {
        const string server = "ssh:SHA256:fixture-one:root";
        const string other = "ssh:SHA256:fixture-two:root";
        TerminalCommandHistoryStore.Clear();
        assert(TerminalCommandHistoryStore.Load(server).Count == 0, "a new scope has learned nothing");

        assert(TerminalCommandHistoryStore.RecordSuccess(server, "df -hT") &&
               TerminalCommandHistoryStore.RecordSuccess(server, "uptime") &&
               TerminalCommandHistoryStore.RecordSuccess(server, "uptime"),
            "successful commands are stored");
        assert(TerminalCommandHistoryStore.Load(server).SequenceEqual(["uptime", "df -hT"]),
            "a repeated command is one row and ranks first");
        assert(TerminalCommandHistoryStore.Load(other).Count == 0, "another server or account sees none of it");

        foreach (var rejected in new[] { "", "ls", " df -h", "df -h ", "df\t-h", "echo 한글", "a\r\nb", new string('x', 201) })
            assert(!TerminalCommandHistoryStore.RecordSuccess(server, rejected), $"rejected: {rejected.Length} characters");
        assert(!TerminalCommandHistoryStore.RecordSuccess("", "uptime") &&
               !TerminalCommandHistoryStore.RecordSuccess(new string('s', 201), "uptime"),
            "a command without a usable scope is not stored");
        assert(TerminalCommandHistoryStore.Load(server).Count == 2, "rejected text left nothing behind");

        for (var index = 0; index < TerminalCommandHistoryStore.MaxPerScope + 20; index++)
            TerminalCommandHistoryStore.RecordSuccess(server, $"echo {index:D4}");
        var trimmed = TerminalCommandHistoryStore.Load(server);
        assert(trimmed.Count == TerminalCommandHistoryStore.MaxPerScope && trimmed[0] == "uptime",
            "a scope keeps its limit and its most used command");

        // At capacity a first success can rank below every retained row.
        foreach (var command in trimmed)
            TerminalCommandHistoryStore.RecordSuccess(server, command);
        TerminalCommandHistoryStore.RecordSuccess(server, "df -h /demo");
        assert(!TerminalCommandHistoryStore.Load(server).Contains("df -h /demo"),
            "a less frequent command does not displace the top commands");

        TerminalCommandHistoryStore.RecordSuccess(other, "hostname");
        assert(TerminalCommandHistoryStore.Clear() == TerminalCommandHistoryStore.MaxPerScope + 1 &&
               TerminalCommandHistoryStore.Load(server).Count == 0 &&
               TerminalCommandHistoryStore.Load(other).Count == 0,
            "the stored row count respects the scope limit before clearing");
    }
}
