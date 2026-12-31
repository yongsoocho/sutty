using Microsoft.Data.Sqlite;
using sutty.Core.Plugins;
using System.Text.Json;
using static sutty.Core.Security.LocalCredentialVault.WindowsDpapi;

namespace sutty.Command;

public sealed record ChatHeader(string Id, string Title, AiProvider Provider, string Server);
public sealed record ChatPrompt(string Question, string Model, string[] Images);
public sealed record SavedTurn(long Id, ChatPrompt Prompt, AiReply? Reply);

public static class ChatStore
{
    // Do not let a first post queued before a successful reset recreate a deleted chat.
    private static readonly object ResetGate = new();
    private static long _revision;
    public static long Revision { get { lock (ResetGate) return _revision; } }

    internal static void CommitReset(SqliteTransaction transaction)
    {
        lock (ResetGate)
        {
            transaction.Commit();
            _revision++;
        }
    }

    private static SqliteConnection Open()
    {
        var db = Db.Open();
        try
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS ai_chats(id TEXT PRIMARY KEY, header BLOB NOT NULL);
                CREATE TABLE IF NOT EXISTS ai_turns(id INTEGER PRIMARY KEY AUTOINCREMENT, chat TEXT NOT NULL, prompt BLOB NOT NULL, reply BLOB);
                CREATE INDEX IF NOT EXISTS ai_by_chat ON ai_turns(chat,id);
                CREATE TABLE IF NOT EXISTS ai_images(turn INTEGER, slot INTEGER, image BLOB NOT NULL, PRIMARY KEY(turn,slot)) WITHOUT ROWID;
                """;
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static byte[] Pack<T>(T value) => Protect(JsonSerializer.SerializeToUtf8Bytes(value));
    private static T Read<T>(object blob) => JsonSerializer.Deserialize<T>(Unprotect((byte[])blob)) ?? throw new InvalidDataException();

    public static List<ChatHeader> List()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT header FROM ai_chats ORDER BY rowid DESC";
        using var rows = cmd.ExecuteReader();
        var result = new List<ChatHeader>();
        while (rows.Read()) result.Add(Read<ChatHeader>(rows[0]));
        return result;
    }

    public static long Append(ChatHeader header, bool first, string question, string model, AiAttachment[] files, long? expectedRevision = null)
    {
        var images = files.Where(f => f.IsImage).ToArray();
        var payloads = images.Select(f => Protect(f.Bytes.ToArray())).ToArray();
        var prompt = Pack(new ChatPrompt(question, model, images.Select(f => f.Name).ToArray()));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        if (expectedRevision.HasValue && expectedRevision.Value != Revision)
            throw new OperationCanceledException();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$chat", header.Id);
        if (first)
        {
            cmd.CommandText = "INSERT INTO ai_chats VALUES($chat,$header)";
            cmd.Parameters.AddWithValue("$header", Pack(header));
            cmd.ExecuteNonQuery();
        }
        cmd.CommandText = "INSERT INTO ai_turns(chat,prompt) SELECT id,$prompt FROM ai_chats WHERE id=$chat";
        cmd.Parameters.AddWithValue("$prompt", prompt);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Chat removed");
        cmd.CommandText = "SELECT last_insert_rowid()";
        var id = (long)cmd.ExecuteScalar()!;
        for (int i = 0; i < payloads.Length; i++)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO ai_images VALUES($turn,$slot,$image)";
            cmd.Parameters.AddWithValue("$turn", id);
            cmd.Parameters.AddWithValue("$slot", i);
            cmd.Parameters.AddWithValue("$image", payloads[i]);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return id;
    }

    public static void Answer(long id, AiReply reply)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE ai_turns SET reply=$reply WHERE id=$id";
        cmd.Parameters.AddWithValue("$reply", Pack(reply));
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Turn removed");
    }

    public static List<SavedTurn> Load(string chat)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,prompt,reply FROM ai_turns WHERE chat=$chat ORDER BY id";
        cmd.Parameters.AddWithValue("$chat", chat);
        using var rows = cmd.ExecuteReader();
        var result = new List<SavedTurn>();
        while (rows.Read()) result.Add(new(rows.GetInt64(0), Read<ChatPrompt>(rows[1]), rows.IsDBNull(2) ? null : Read<AiReply>(rows[2])));
        return result;
    }

    public static byte[] Image(long turn, int slot)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT image FROM ai_images WHERE turn=$turn AND slot=$slot";
        cmd.Parameters.AddWithValue("$turn", turn);
        cmd.Parameters.AddWithValue("$slot", slot);
        return Unprotect((byte[])cmd.ExecuteScalar()!);
    }

    public static void Delete(string chat)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM ai_images WHERE turn IN (SELECT id FROM ai_turns WHERE chat=$chat);
            DELETE FROM ai_turns WHERE chat=$chat;
            DELETE FROM ai_chats WHERE id=$chat;
            """;
        cmd.Parameters.AddWithValue("$chat", chat);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
}
