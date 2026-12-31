using System.Security.Cryptography;
using System.Text;
using sutty.Core.Plugins;
using static sutty.Core.Security.LocalCredentialVault.WindowsDpapi;

namespace sutty.Command;

// Only explicit memory keys are cached. Local credentials are read on demand so
// another process can replace or delete them without a background synchronizer.
public static class AssistantKeys
{
    private static readonly Dictionary<string, string> Memory = new();

    public static string Scope(AiProvider provider, string server, string model)
    {
        model = model.Trim();
        if (model.Length == 0) return "";
        if (model.Any(char.IsControl)) throw new ArgumentException("Invalid model ID.");
        var endpoint = provider switch
        {
            AiProvider.Vllm => "vllm|" + (AiAssistantClient.NormalizeServer(server) ?? throw new ArgumentException()),
            AiProvider.OpenAi or AiProvider.Claude or AiProvider.Gemini => provider.ToString(),
            _ => ""
        };
        // A legacy provider-only entry has no reliable model association.
        return endpoint.Length == 0 ? "" : endpoint + "\n" + model;
    }

    public static (string Key, bool Local) Get(string scope)
    {
        if (scope.Length == 0) return ("", false);
        lock (Memory)
        {
            if (Memory.TryGetValue(scope, out var key)) return (key, false);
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
                return (text[(scope.Length + 1)..], true);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
    }

    private static string Id(string scope) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)));

    public static void Set(string scope, string key, bool local)
    {
        if (scope.Length == 0) return;
        lock (Memory)
        {
            if (local || !Memory.ContainsKey(scope))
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
            if (local || key.Length == 0) Memory.Remove(scope);
            else Memory[scope] = key;
        }
    }

    internal static void Forget() { lock (Memory) Memory.Clear(); }
}
