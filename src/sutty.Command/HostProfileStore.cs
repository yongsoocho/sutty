using Microsoft.Data.Sqlite;
using sutty.Core.Terminal;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace sutty.Command;

public static class HostEnvironments
{
    public const string Unclassified = "Unclassified";
    public const string Development = "Development";
    public const string Staging = "Staging";
    public const string Production = "Production";

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "development" or "dev" => Development,
        "staging" or "stage" => Staging,
        "production" or "prod" => Production,
        _ => Unclassified,
    };

    /// <summary>A host marked as production by its environment or by a tag such as <c>prod-db</c>.</summary>
    public static bool IsProduction(string? environment, IEnumerable<string> tags) =>
        Normalize(environment) == Production || tags.Select(tag => tag.Trim().ToLowerInvariant()).Any(tag =>
            tag is "prod" or "production" || tag.StartsWith("prod-") || tag.StartsWith("prod_"));
}

/// <summary>
/// A reusable, non-secret connection profile. Credential values live in the encrypted
/// local vault and are referenced only by <see cref="CredentialId"/>.
/// </summary>
public sealed class HostProfile
{
    public string LaunchKind { get; init; } = "SuttySsh";
    public string LaunchCommand { get; init; } = "";
    /// <summary>A plaintext Telnet host: an address and a port. It has no credential, route or tunnel.</summary>
    public bool IsTelnet => LaunchKind == HostProfileStore.TelnetKind;
    public bool IsExternalCommand => LaunchKind != "SuttySsh" && !IsTelnet;

    // Transient registry launch policy. Never store it on a vault profile.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TryAgentBeforePassword { get; init; }
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; } = 22;
    public string Username { get; init; } = "";
    public string AuthMethod { get; init; } = "Password";
    public string PrivateKeyPath { get; init; } = "";
    public List<string> Tags { get; init; } = [];
    public string GroupName { get; init; } = "";
    public string Environment { get; init; } = HostEnvironments.Unclassified;
    public bool IsFavorite { get; init; }
    public string? CredentialId { get; init; }
    public string AuthenticationAlias { get; init; } = "";
    public HostRouteProfile Route { get; init; } = new();
    public List<HostTunnelProfile> Tunnels { get; init; } = [];
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; }
    public DateTimeOffset? LastConnectedAtUtc { get; init; }
}

public sealed class HostProfileDraft
{
    public string LaunchKind { get; set; } = "SuttySsh";
    public string LaunchCommand { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string Username { get; set; } = "";
    public string AuthMethod { get; set; } = "Password";
    public string PrivateKeyPath { get; set; } = "";
    public IEnumerable<string>? Tags { get; set; }
    public string GroupName { get; set; } = "";
    public string Environment { get; set; } = HostEnvironments.Unclassified;
    public bool IsFavorite { get; set; }
    public string? CredentialId { get; set; }
    // Null preserves the alias when an older edit surface saves a profile.
    public string? AuthenticationAlias { get; set; }
    public HostRouteProfile Route { get; set; } = new();
    public IEnumerable<HostTunnelProfile>? Tunnels { get; set; }
}

/// <summary>
/// SQLite repository for saved hosts. Connection attempts remain append-only in
/// <see cref="HostHistoryStore"/>; this table represents explicit user-managed profiles.
/// </summary>
public static partial class HostProfileStore
{
    public const string TelnetKind = "Telnet";
    private const int MaxProfiles = 10_000;
    private const string LegacyPinsMigration = "host_profiles_from_legacy_pins_v1";
    private static readonly object Gate = new();
    private static bool _initialized;
    private static string? _initializedDatabasePath;
    public static event EventHandler? Changed;

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized && string.Equals(_initializedDatabasePath, Db.DbPath, StringComparison.OrdinalIgnoreCase)) return;

            using var connection = Db.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    CREATE TABLE IF NOT EXISTS host_profiles (
                        id                TEXT PRIMARY KEY,
                        display_name      TEXT NOT NULL,
                        host              TEXT NOT NULL,
                        port              INTEGER NOT NULL,
                        username          TEXT NOT NULL DEFAULT '',
                        auth_method       TEXT NOT NULL DEFAULT 'Password',
                        private_key_path  TEXT NOT NULL DEFAULT '',
                        tags_json         TEXT NOT NULL DEFAULT '[]',
                        group_name        TEXT NOT NULL DEFAULT '',
                        environment       TEXT NOT NULL DEFAULT 'Unclassified',
                        is_favorite       INTEGER NOT NULL DEFAULT 0,
                        credential_id     TEXT,
                        route_json        TEXT NOT NULL DEFAULT '{}',
                        tunnels_json      TEXT NOT NULL DEFAULT '[]',
                        created_at_utc    TEXT NOT NULL,
                        updated_at_utc    TEXT NOT NULL,
                        last_connected_at_utc TEXT,
                        CHECK (port BETWEEN 1 AND 65535),
                        CHECK (is_favorite IN (0, 1))
                    );
                    CREATE INDEX IF NOT EXISTS idx_host_profiles_host
                        ON host_profiles(host COLLATE NOCASE, port);
                    CREATE INDEX IF NOT EXISTS idx_host_profiles_order
                        ON host_profiles(is_favorite DESC, last_connected_at_utc DESC, display_name COLLATE NOCASE);

                    CREATE TABLE IF NOT EXISTS personal_host_routes (
                        host_id TEXT PRIMARY KEY,
                        mode TEXT NOT NULL CHECK(mode IN ('Direct','Bastion')),
                        gateway_id TEXT,
                        CHECK ((mode = 'Direct' AND gateway_id IS NULL) OR
                               (mode = 'Bastion' AND gateway_id IS NOT NULL))
                    );
                    CREATE TRIGGER IF NOT EXISTS remove_personal_route AFTER DELETE ON host_profiles
                    BEGIN DELETE FROM personal_host_routes WHERE host_id = OLD.id; END;

                    CREATE TABLE IF NOT EXISTS storage_migrations (
                        id             TEXT PRIMARY KEY,
                        applied_at_utc TEXT NOT NULL
                    );
                    """;
                command.ExecuteNonQuery();
            }

            EnsureConnectionOptionColumns(connection);

            MigrateLegacyPins(connection);
            MigrateCommandFavorites(connection);
            _initialized = true;
            _initializedDatabasePath = Db.DbPath;
        }
    }

    public static HostProfile Save(HostProfileDraft draft, string? existingId = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        EnsureInitialized();

        if (draft.AuthenticationAlias is null && !string.IsNullOrWhiteSpace(existingId))
            draft.AuthenticationAlias = GetById(existingId)?.AuthenticationAlias;
        var normalized = Normalize(draft);
        var id = string.IsNullOrWhiteSpace(existingId)
            ? Guid.NewGuid().ToString("N")
            : NormalizeId(existingId);

        using var connection = Db.Open();
        using var transaction = connection.BeginTransaction();

        // Imported portable identifiers can be new too; do not let them bypass the storage bound.
        using (var count = connection.CreateCommand())
        {
            count.Transaction = transaction;
            count.CommandText = "SELECT COUNT(*) FROM host_profiles WHERE NOT EXISTS (SELECT 1 FROM host_profiles WHERE id = $id)";
            count.Parameters.AddWithValue("$id", id);
            if (Convert.ToInt32(count.ExecuteScalar()) >= MaxProfiles)
                throw new InvalidOperationException($"A maximum of {MaxProfiles} saved hosts is supported.");
        }

        var now = DateTimeOffset.UtcNow;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO host_profiles (
                    id, display_name, host, port, username, auth_method,
                    private_key_path, tags_json, group_name, environment,
                    is_favorite, credential_id, route_json, tunnels_json,
                    created_at_utc, updated_at_utc,
                    last_connected_at_utc, authentication_alias, launch_kind, launch_command)
                VALUES (
                    $id, $displayName, $host, $port, $username, $authMethod,
                    $privateKeyPath, $tags, $groupName, $environment,
                    $favorite, $credentialId, $route, $tunnels, $now, $now, NULL, $authenticationAlias, $launchKind, $launchCommand)
                ON CONFLICT(id) DO UPDATE SET
                    display_name = excluded.display_name,
                    host = excluded.host,
                    port = excluded.port,
                    username = excluded.username,
                    auth_method = excluded.auth_method,
                    private_key_path = excluded.private_key_path,
                    tags_json = excluded.tags_json,
                    group_name = excluded.group_name,
                    environment = excluded.environment,
                    is_favorite = excluded.is_favorite,
                    credential_id = excluded.credential_id,
                    authentication_alias = excluded.authentication_alias,
                    launch_kind = excluded.launch_kind,
                    launch_command = excluded.launch_command,
                    route_json = excluded.route_json,
                    tunnels_json = excluded.tunnels_json,
                    updated_at_utc = excluded.updated_at_utc
                """;
            AddDraftParameters(command, id, normalized, now);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        NotifyChanged();
        return GetById(id) ?? throw new InvalidOperationException("The saved host could not be reloaded.");
    }

    public static HostProfile? GetById(string id)
    {
        EnsureInitialized();
        id = NormalizeId(id);
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM host_profiles WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>Copy local definitions without sharing a deletable vault binding.</summary>
    public static HostProfile Duplicate(string id, string displayName)
    {
        var source = GetById(id) ?? throw new ArgumentException("The saved host no longer exists.", nameof(id));
        var draft = ToDraft(source);
        draft.DisplayName = displayName;
        draft.CredentialId = null;
        return Save(draft);
    }

    public static HostProfileDraft ToDraft(HostProfile profile) => new()
    {
        LaunchKind = profile.LaunchKind, LaunchCommand = profile.LaunchCommand,
        DisplayName = profile.DisplayName, Host = profile.Host, Port = profile.Port,
        Username = profile.Username, AuthMethod = profile.AuthMethod, PrivateKeyPath = profile.PrivateKeyPath,
        Tags = [.. profile.Tags], GroupName = profile.GroupName, Environment = profile.Environment,
        IsFavorite = profile.IsFavorite, CredentialId = profile.CredentialId,
        AuthenticationAlias = profile.AuthenticationAlias, Route = profile.Route with { },
        Tunnels = profile.Tunnels.Select(tunnel => tunnel with { }).ToList(),
    };

    public static bool UpdateOrganization(HostProfile original, string name, string group,
        IEnumerable<string> tags, string environment)
    {
        ArgumentNullException.ThrowIfNull(original);
        var display = LimitClean(name, 128, "display name");
        if (display.Length == 0) throw new ArgumentException("A display name is required.");
        var folder = LimitClean(group, 64, "group name");
        var labels = tags.Select(tag => LimitClean(tag, 32, "tag")).Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (labels.Length > 16) throw new ArgumentException("Choose at most 16 tags.");

        EnsureInitialized();
        using var db = Db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE host_profiles SET display_name = $name, group_name = $group, tags_json = $tags,
                environment = $environment, updated_at_utc = $now
            WHERE id = $id AND launch_kind IN ('SuttySsh', 'Telnet') AND updated_at_utc = $expected
            """;
        command.Parameters.AddWithValue("$name", display);
        command.Parameters.AddWithValue("$group", folder);
        command.Parameters.AddWithValue("$tags", SerializeTags(labels));
        command.Parameters.AddWithValue("$environment", HostEnvironments.Normalize(environment));
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", original.Id);
        command.Parameters.AddWithValue("$expected", original.UpdatedAtUtc.ToString("O"));
        if (command.ExecuteNonQuery() != 1) return false;
        NotifyChanged();
        return true;
    }

    public static void SetAuthenticationAlias(string id, string alias)
    {
        var profile = GetById(id) ?? throw new ArgumentException("The saved host no longer exists.", nameof(id));
        var draft = ToDraft(profile);
        draft.AuthenticationAlias = alias;
        Save(draft, id);
    }

    internal static HostProfileDraft ValidateDraft(HostProfileDraft draft) => Normalize(draft);

    public static List<HostProfile> GetAll(string? query = null, int limit = 1_000)
    {
        EnsureInitialized();
        limit = Math.Clamp(limit, 1, MaxProfiles);
        query = query?.Trim() ?? "";

        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM host_profiles
            WHERE $query = ''
               OR display_name LIKE $pattern ESCAPE '\'
               OR host LIKE $pattern ESCAPE '\'
               OR launch_command LIKE $pattern ESCAPE '\'
               OR username LIKE $pattern ESCAPE '\'
               OR group_name LIKE $pattern ESCAPE '\'
               OR tags_json LIKE $pattern ESCAPE '\'
            ORDER BY is_favorite DESC,
                     CASE WHEN last_connected_at_utc IS NULL THEN 1 ELSE 0 END,
                     last_connected_at_utc DESC,
                     display_name COLLATE NOCASE
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$query", query);
        command.Parameters.AddWithValue("$pattern", $"%{EscapeLike(query)}%");
        command.Parameters.AddWithValue("$limit", limit);

        var profiles = new List<HostProfile>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            profiles.Add(Read(reader));
        return profiles;
    }

    public static bool Delete(string id)
    {
        EnsureInitialized();
        id = NormalizeId(id);
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM host_profiles WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        var deleted = command.ExecuteNonQuery() > 0;
        if (deleted) NotifyChanged();
        return deleted;
    }

    public static void SetFavorite(string id, bool favorite)
    {
        EnsureInitialized();
        id = NormalizeId(id);
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE host_profiles
            SET is_favorite = $favorite, updated_at_utc = $now
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$favorite", favorite ? 1 : 0);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        NotifyChanged();
    }

    public static void MarkConnected(string id, DateTimeOffset? connectedAtUtc = null)
    {
        EnsureInitialized();
        id = NormalizeId(id);
        var now = connectedAtUtc ?? DateTimeOffset.UtcNow;
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE host_profiles
            SET last_connected_at_utc = $connected, updated_at_utc = $connected
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$connected", now.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        NotifyChanged();
    }

    private static void MigrateLegacyPins(SqliteConnection connection)
    {
        using (var applied = connection.CreateCommand())
        {
            applied.CommandText = "SELECT 1 FROM storage_migrations WHERE id = $id";
            applied.Parameters.AddWithValue("$id", LegacyPinsMigration);
            if (applied.ExecuteScalar() is not null) return;
        }

        using var transaction = connection.BeginTransaction();

        var legacy = new List<HostProfileDraft>();
        if (TableExists(connection, "host_pins", transaction))
        {
            using var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = """
                    SELECT alias, hostname, username, port, auth_method,
                           private_key_path, tags_json
                    FROM host_pins
                    LIMIT 10000
                    """;
            using (var reader = read.ExecuteReader())
            {
                while (reader.Read())
                {
                    legacy.Add(new HostProfileDraft
                    {
                        DisplayName = reader.GetString(0),
                        Host = reader.GetString(1),
                        Username = reader.GetString(2),
                        Port = reader.GetInt32(3) is >= 1 and <= 65535 ? reader.GetInt32(3) : 22,
                        AuthMethod = reader.GetString(4),
                        PrivateKeyPath = reader.GetString(5),
                        Tags = DeserializeTags(reader.GetString(6)),
                        IsFavorite = true,
                    });
                }
            }
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var item in legacy)
        {
            HostProfileDraft normalized;
            try
            {
                normalized = Normalize(item);
            }
            catch (ArgumentException)
            {
                continue;
            }

            var identity = $"{normalized.Host.ToLowerInvariant()}:{normalized.Port}:{normalized.Username.ToLowerInvariant()}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
            var id = $"legacy_{hash[..24]}";

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO host_profiles (
                    id, display_name, host, port, username, auth_method,
                    private_key_path, tags_json, group_name, environment,
                    is_favorite, credential_id, route_json, tunnels_json,
                    created_at_utc, updated_at_utc,
                    last_connected_at_utc)
                VALUES (
                    $id, $displayName, $host, $port, $username, $authMethod,
                    $privateKeyPath, $tags, $groupName, $environment,
                    1, NULL, $route, $tunnels, $now, $now, NULL)
                """;
            AddDraftParameters(insert, id, normalized, now);
            insert.ExecuteNonQuery();
        }

        using (var complete = connection.CreateCommand())
        {
            complete.Transaction = transaction;
            complete.CommandText = """
                INSERT INTO storage_migrations (id, applied_at_utc)
                VALUES ($id, $now)
                """;
            complete.Parameters.AddWithValue("$id", LegacyPinsMigration);
            complete.Parameters.AddWithValue("$now", now.ToString("O"));
            complete.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private static bool TableExists(
        SqliteConnection connection,
        string table,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name";
        command.Parameters.AddWithValue("$name", table);
        return command.ExecuteScalar() is not null;
    }

    private static void EnsureConnectionOptionColumns(SqliteConnection connection)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var inspect = connection.CreateCommand())
        {
            inspect.CommandText = "PRAGMA table_info(host_profiles)";
            using var reader = inspect.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
        }

        if (!columns.Contains("route_json"))
        {
            using var addRoute = connection.CreateCommand();
            addRoute.CommandText = "ALTER TABLE host_profiles ADD COLUMN route_json TEXT NOT NULL DEFAULT '{}'";
            addRoute.ExecuteNonQuery();
        }
        if (!columns.Contains("tunnels_json"))
        {
            using var addTunnels = connection.CreateCommand();
            addTunnels.CommandText = "ALTER TABLE host_profiles ADD COLUMN tunnels_json TEXT NOT NULL DEFAULT '[]'";
            addTunnels.ExecuteNonQuery();
        }
        if (!columns.Contains("authentication_alias"))
        {
            using var addAlias = connection.CreateCommand();
            addAlias.CommandText = "ALTER TABLE host_profiles ADD COLUMN authentication_alias TEXT NOT NULL DEFAULT ''";
            addAlias.ExecuteNonQuery();
        }
        foreach (var (name, defaultValue) in new[] { ("launch_kind", "SuttySsh"), ("launch_command", "") })
        {
            if (columns.Contains(name)) continue;
            using var add = connection.CreateCommand();
            add.CommandText = $"ALTER TABLE host_profiles ADD COLUMN {name} TEXT NOT NULL DEFAULT '{defaultValue}'";
            add.ExecuteNonQuery();
        }
    }

    private static void AddDraftParameters(
        SqliteCommand command,
        string id,
        HostProfileDraft draft,
        DateTimeOffset now)
    {
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$launchKind", draft.LaunchKind);
        command.Parameters.AddWithValue("$launchCommand", draft.LaunchCommand);
        command.Parameters.AddWithValue("$displayName", draft.DisplayName);
        command.Parameters.AddWithValue("$host", draft.Host);
        command.Parameters.AddWithValue("$port", draft.Port);
        command.Parameters.AddWithValue("$username", draft.Username);
        command.Parameters.AddWithValue("$authMethod", draft.AuthMethod);
        command.Parameters.AddWithValue("$privateKeyPath", draft.PrivateKeyPath);
        command.Parameters.AddWithValue("$tags", SerializeTags(draft.Tags));
        command.Parameters.AddWithValue("$groupName", draft.GroupName);
        command.Parameters.AddWithValue("$environment", draft.Environment);
        command.Parameters.AddWithValue("$favorite", draft.IsFavorite ? 1 : 0);
        command.Parameters.AddWithValue("$credentialId", (object?)draft.CredentialId ?? DBNull.Value);
        command.Parameters.AddWithValue("$authenticationAlias", draft.AuthenticationAlias ?? "");
        command.Parameters.AddWithValue("$route", SerializeRoute(draft.Route));
        command.Parameters.AddWithValue("$tunnels", SerializeTunnels(draft.Tunnels));
        command.Parameters.AddWithValue("$now", now.ToString("O"));
    }

    private static HostProfileDraft Normalize(HostProfileDraft draft)
    {
        var telnet = draft.LaunchKind == TelnetKind;
        if (telnet)
        {
            // Nothing of an SSH host may stay behind in a protocol that sends everything in plaintext.
            draft = new HostProfileDraft
            {
                LaunchKind = TelnetKind, DisplayName = draft.DisplayName, Host = draft.Host,
                Port = draft.Port is >= 1 and <= 65535 ? draft.Port : 23, Tags = draft.Tags,
                GroupName = draft.GroupName, Environment = draft.Environment, IsFavorite = draft.IsFavorite,
            };
        }
        else if (!string.Equals(draft.LaunchKind, "SuttySsh", StringComparison.Ordinal))
            return NormalizeCommandDraft(draft);
        if (!string.IsNullOrWhiteSpace(draft.LaunchCommand))
            throw new ArgumentException("An SSH profile cannot contain an external launch command.", nameof(draft));
        var host = draft.Host?.Trim() ?? "";
        if (host.Length is < 1 or > 255 || host.Any(char.IsControl))
            throw new ArgumentException("A valid host name or address is required.", nameof(draft));

        var port = draft.Port is >= 1 and <= 65535 ? draft.Port : 22;
        var displayName = string.IsNullOrWhiteSpace(draft.DisplayName)
            ? host
            : draft.DisplayName.Trim();
        if (displayName.Length > 128 || displayName.Any(char.IsControl))
            throw new ArgumentException("The saved host name is invalid.", nameof(draft));

        var username = draft.Username?.Trim() ?? "";
        if (username.Length > 128 || username.Any(char.IsControl))
            throw new ArgumentException("The user name is invalid.", nameof(draft));

        var authMethod = NormalizeAuthMethod(draft.AuthMethod);
        var keyPath = authMethod == "PublicKey" ? draft.PrivateKeyPath?.Trim() ?? "" : "";
        if (keyPath.Length > 2_048 || keyPath.Any(char.IsControl))
            throw new ArgumentException("The private-key path is invalid.", nameof(draft));

        var group = draft.GroupName?.Trim() ?? "";
        if (group.Length > 64 || group.Any(char.IsControl))
            throw new ArgumentException("The group name is invalid.", nameof(draft));

        var credentialId = string.IsNullOrWhiteSpace(draft.CredentialId)
            ? null
            : NormalizeId(draft.CredentialId);

        return new HostProfileDraft
        {
            LaunchKind = draft.LaunchKind,
            DisplayName = displayName,
            Host = host,
            Port = port,
            Username = username,
            AuthMethod = authMethod,
            PrivateKeyPath = keyPath,
            Tags = NormalizeTags(draft.Tags),
            GroupName = group,
            Environment = HostEnvironments.Normalize(draft.Environment),
            IsFavorite = draft.IsFavorite,
            CredentialId = credentialId,
            AuthenticationAlias = LimitClean(draft.AuthenticationAlias, 64, "authentication alias"),
            Route = NormalizeRoute(draft.Route),
            Tunnels = NormalizeTunnels(draft.Tunnels),
        };
    }

    private static string NormalizeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("A saved-host id is required.", nameof(id));
        id = id.Trim();
        if (id.Length > 128 || id.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
            throw new ArgumentException("The saved-host id contains unsupported characters.", nameof(id));
        return id;
    }

    private static List<string> NormalizeTags(IEnumerable<string>? tags) =>
        tags?.Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Where(tag => tag.Length <= 32 && !tag.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToList()
        ?? [];

    private static string SerializeTags(IEnumerable<string>? tags) =>
        JsonSerializer.Serialize(NormalizeTags(tags), CommandJsonContext.Default.ListString);

    private static List<string> DeserializeTags(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            return NormalizeTags(JsonSerializer.Deserialize(value, CommandJsonContext.Default.ListString));
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string NormalizeAuthMethod(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "publickey" or "public-key" or "key" => "PublicKey",
        "agent" or "sshagent" or "ssh-agent" => "Agent",
        "keyboardinteractive" or "keyboard-interactive" or "otp" => "KeyboardInteractive",
        _ => "Password",
    };

    private static HostRouteProfile NormalizeRoute(HostRouteProfile? route)
    {
        route ??= new HostRouteProfile();
        if (route.State != SavedRouteState.Valid)
            throw new ArgumentException(
                "Select and save a supported connection route before connecting.", nameof(route));
        if (!TryNormalizeRouteType(route.Type, out var type))
            throw new ArgumentException(
                "The saved route type is not supported.", nameof(route));
        var usesHost = type is "HttpConnect" or "Socks4" or "Socks5" or
            "SshJump";
        var host = usesHost ? LimitClean(route.Host, 255, "route host") : "";
        var port = usesHost && route.Port is >= 1 and <= 65_535 ? route.Port : 0;
        if (usesHost && (string.IsNullOrWhiteSpace(host) || port == 0))
            throw new ArgumentException("A saved route requires a valid host and port.", nameof(route));

        var command = type == "ExternalProxyCommand"
            ? LimitClean(route.Command, 4_096, "ProxyCommand")
            : "";
        if (type == "ExternalProxyCommand" && string.IsNullOrWhiteSpace(command))
            throw new ArgumentException("A saved ProxyCommand route requires a command.", nameof(route));

        var auth = type == "SshJump" ? NormalizeAuthMethod(route.AuthMethod) : "Password";
        var keyPath = type == "SshJump" && auth == "PublicKey"
            ? LimitClean(route.PrivateKeyPath, 2_048, "route private-key path")
            : "";
        return new HostRouteProfile
        {
            Id = string.IsNullOrWhiteSpace(route.Id)
                ? type.ToLowerInvariant()
                : LimitClean(route.Id, 128, "route id"),
            Type = type,
            Host = host,
            Port = port,
            Username = usesHost ? LimitClean(route.Username, 128, "route username") : "",
            AuthMethod = auth,
            PrivateKeyPath = keyPath,
            Command = command,
            ProxyDns = route.ProxyDns,
            DisableDirect = route.DisableDirect || route.LegacyDisableDirect == true,
        };
    }

    private static bool TryNormalizeRouteType(string? value, out string type)
    {
        type = (value?.Trim() ?? "").ToLowerInvariant() switch
        {
            "" or "direct" => "Direct",
            "httpconnect" => "HttpConnect",
            "socks4" => "Socks4",
            "socks5" => "Socks5",
            "sshjump" => "SshJump",
            "externalproxycommand" => "ExternalProxyCommand",
            _ => "",
        };
        return type.Length > 0;
    }

    private static List<HostTunnelProfile> NormalizeTunnels(IEnumerable<HostTunnelProfile>? tunnels)
    {
        var normalized = new List<HostTunnelProfile>();
        foreach (var tunnel in tunnels ?? [])
        {
            if (normalized.Count >= 32)
                break;
            var type = tunnel.Type?.Trim() switch
            {
                "Remote" => "Remote",
                "Dynamic" => "Dynamic",
                _ => "Local",
            };
            var bindHost = LimitClean(tunnel.BindHost, 255, "tunnel bind host");
            if (string.IsNullOrWhiteSpace(bindHost) || tunnel.BindPort is < 1 or > 65_535)
                throw new ArgumentException("A tunnel requires a valid bind host and port.", nameof(tunnels));
            var destinationHost = type == "Dynamic"
                ? "127.0.0.1"
                : LimitClean(tunnel.DestinationHost, 255, "tunnel destination host");
            var destinationPort = type == "Dynamic" ? 0 : tunnel.DestinationPort;
            if (type != "Dynamic" &&
                (string.IsNullOrWhiteSpace(destinationHost) || destinationPort is < 1 or > 65_535))
            {
                throw new ArgumentException(
                    "A local or remote tunnel requires a valid destination.", nameof(tunnels));
            }
            normalized.Add(new HostTunnelProfile
            {
                Type = type,
                BindHost = bindHost,
                BindPort = tunnel.BindPort,
                DestinationHost = destinationHost,
                DestinationPort = destinationPort,
            });
        }
        return normalized;
    }

    private static string LimitClean(string? value, int maximumLength, string field)
    {
        var normalized = value?.Trim() ?? "";
        if (normalized.Length > maximumLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"The {field} is invalid.", nameof(value));
        return normalized;
    }

    private static string SerializeRoute(HostRouteProfile? route) => JsonSerializer.Serialize(
        NormalizeRoute(route), CommandJsonContext.Default.HostRouteProfile);

    private static HostRouteProfile DeserializeRoute(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return new HostRouteProfile();
        HostRouteProfile? route;
        try
        {
            route = JsonSerializer.Deserialize(value, CommandJsonContext.Default.HostRouteProfile);
        }
        catch (JsonException)
        {
            return CreateInvalidRoute(SavedRouteState.Corrupt, "");
        }

        if (route is null)
            return CreateInvalidRoute(SavedRouteState.Corrupt, "");

        // Recognize the opaque sentinel emitted in memory by the previous Alpha. It was
        // never intended to be connectable, but could have been written by an edit flow.
        if (string.Equals(route.Id, "invalid-route", StringComparison.Ordinal) &&
            string.Equals(route.Type, "Direct", StringComparison.OrdinalIgnoreCase) &&
            route.DisableDirect)
        {
            return CreateInvalidRoute(SavedRouteState.Corrupt, route.Type);
        }

        if (!TryNormalizeRouteType(route.Type, out _))
            return CreateInvalidRoute(SavedRouteState.Unsupported, route.Type);

        try
        {
            return NormalizeRoute(route);
        }
        catch (ArgumentException)
        {
            return CreateInvalidRoute(SavedRouteState.Corrupt, route.Type);
        }
    }

    private static HostRouteProfile CreateInvalidRoute(SavedRouteState state, string? sourceType)
    {
        var cleanSourceType = string.Concat((sourceType ?? "")
            .Where(character => !char.IsControl(character))
            .Take(64));
        return new HostRouteProfile
        {
            Id = "invalid-route",
            Type = "Direct",
            DisableDirect = true,
            State = state,
            ErrorCode = state == SavedRouteState.Unsupported
                ? SavedRouteErrorCodes.Unsupported
                : SavedRouteErrorCodes.Corrupt,
            SourceType = cleanSourceType,
        };
    }

    private static string SerializeTunnels(IEnumerable<HostTunnelProfile>? tunnels) => JsonSerializer.Serialize(
        NormalizeTunnels(tunnels), CommandJsonContext.Default.ListHostTunnelProfile);

    private static List<HostTunnelProfile> DeserializeTunnels(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            return NormalizeTunnels(JsonSerializer.Deserialize(
                value, CommandJsonContext.Default.ListHostTunnelProfile));
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return [];
        }
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static HostProfile Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        DisplayName = reader.GetString(1),
        Host = reader.GetString(2),
        Port = reader.GetInt32(3),
        Username = reader.GetString(4),
        AuthMethod = reader.GetString(5),
        PrivateKeyPath = reader.GetString(6),
        Tags = DeserializeTags(reader.GetString(7)),
        GroupName = reader.GetString(8),
        Environment = HostEnvironments.Normalize(reader.GetString(9)),
        IsFavorite = reader.GetInt32(10) != 0,
        CredentialId = reader.IsDBNull(11) ? null : reader.GetString(11),
        Route = DeserializeRoute(reader.GetString(12)),
        Tunnels = DeserializeTunnels(reader.GetString(13)),
        CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(14)),
        UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(15)),
        LastConnectedAtUtc = reader.IsDBNull(16) ? null : DateTimeOffset.Parse(reader.GetString(16)),
        AuthenticationAlias = reader.GetString(17),
        LaunchKind = reader.GetString(18),
        LaunchCommand = reader.GetString(19),
    };

    private const string SelectColumns = """
        id, display_name, host, port, username, auth_method,
        private_key_path, tags_json, group_name, environment,
        is_favorite, credential_id, route_json, tunnels_json,
        created_at_utc, updated_at_utc,
        last_connected_at_utc, authentication_alias, launch_kind, launch_command
        """;
}
