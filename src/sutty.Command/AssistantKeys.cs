using System.Security.Cryptography;
using System.Text;
using sutty.Core.Plugins;
using static sutty.Core.Security.LocalCredentialVault.WindowsDpapi;

namespace sutty.Command;

// Shared by chats in this process. A key is bound to one provider and, for vLLM,
// one normalized endpoint. Never use the model name as a credential scope.
public static class AssistantKeys
{
    private static readonly Dictionary<string, (string Key, bool Local)> Cache = new();

    public static string Scope(AiProvider provider, string server) => provider switch
    {
        AiProvider.Vllm => "vllm|" + (AiAssistantClient.NormalizeServer(server) ?? throw new ArgumentException()),
        AiProvider.OpenAi or AiProvider.Claude or AiProvider.Gemini => provider.ToString(),
        _ => ""
    };

    public static (string Key, bool Local) Get(string scope)
    {
        if (scope.Length == 0) return ("", false);
        lock (Cache)
        {
            if (Cache.TryGetValue(scope, out var entry)) return entry;
            using var db = Db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_schema WHERE type='table' AND name='ai_keys'";
            if (cmd.ExecuteScalar() == null) return ("", false);
            cmd.CommandText = "SELECT secret FROM ai_keys WHERE scope=$scope";
            cmd.Parameters.AddWithValue("$scope", Id(scope));
            if (cmd.ExecuteScalar() is not byte[] blob) return ("", false);
            var bytes = Unprotect(blob);
            try
            {
                var text = Encoding.UTF8.GetString(bytes);
                if (!text.StartsWith(scope + "\0", StringComparison.Ordinal)) throw new InvalidDataException();
                return Cache[scope] = (text[(scope.Length + 1)..], true);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
    }

    private static string Id(string scope) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)));

    public static void Set(string scope, string key, bool local)
    {
        if (scope.Length == 0) return;
        lock (Cache)
        {
            if (local || !Cache.TryGetValue(scope, out var old) || old.Local)
            {
                using var db = Db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "CREATE TABLE IF NOT EXISTS ai_keys(scope TEXT PRIMARY KEY, secret BLOB NOT NULL)";
                cmd.ExecuteNonQuery();
                cmd.Parameters.AddWithValue("$scope", Id(scope));
                cmd.CommandText = "DELETE FROM ai_keys WHERE scope=$scope";
                if (local && key.Length != 0)
                {
                    var bytes = Encoding.UTF8.GetBytes(scope + "\0" + key);
                    try { cmd.Parameters.AddWithValue("$secret", Protect(bytes)); }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                    cmd.CommandText = "INSERT OR REPLACE INTO ai_keys(scope,secret) VALUES($scope,$secret)";
                }
                cmd.ExecuteNonQuery();
            }
            Cache[scope] = (key, local);
        }
    }

    internal static void Forget() { lock (Cache) Cache.Clear(); }
}
