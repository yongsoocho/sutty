using sutty.Command;
using sutty.Core.Models;

if (args is ["--putty-profiles"])
{
    PuttySessionLookupTests.CheckWindowsFixtures();
    return;
}

if (args is ["--msix-profile", var phase, var family, var receipt, var outcome, var dataDirectory])
{
    InstalledProfileProbe.Run(phase, family, receipt, outcome, dataDirectory);
    return;
}

var scratch = Path.Combine(Path.GetTempPath(), $"sutty-command-self-test-{Guid.NewGuid():N}");
Directory.CreateDirectory(scratch);
Db.PathOverride = Path.Combine(scratch, "sutty.db");

try
{
    await BroadcastCommandSelfTests.RunAsync();
    PackTests.Run(scratch);
    PuttySessionLookupTests.Run();
    Assert(SuttyLaunchRequestParser.Parse("").Action == SuttyLaunchAction.Default,
        "empty launch arguments open the default workspace");
    Assert(SuttyLaunchRequestParser.Parse("--version").Action == SuttyLaunchAction.ShowVersion,
        "version launch argument");
    var direct = SuttyLaunchRequestParser.Parse("-ssh admin@[2001:db8::1] -P 2222 -t -agent");
    Assert(direct.Target is { Host: "2001:db8::1", Username: "admin", Port: 2222,
        AuthMethod: sutty.Core.Models.SshAuthMethod.Agent }, "SSH IPv6 endpoint");
    Assert(SuttyLaunchRequestParser.Parse("server").Target is { Username: "", Port: 22 },
        "bare host prompts for login");
    // PuTTY 0.83 section 3.11.1: `putty [-ssh] [user@]host [port]`.
    Assert(SuttyLaunchRequestParser.Parse("-ssh admin@server 2222").Target is
        { Host: "server", Username: "admin", Port: 2222 } &&
        SuttyLaunchRequestParser.Parse("server 2222 -l admin").Target is { Username: "admin", Port: 2222 },
        "positional port");
    Assert(SuttyLaunchRequestParser.Parse("-ssh -2 -a -x -C admin@server -P 2222").Target is
        { Host: "server", Username: "admin", Port: 2222, AuthMethod: sutty.Core.Models.SshAuthMethod.Password,
          Forwardings.Count: 0 }, "requests for existing defaults");
    Assert(SuttyLaunchRequestParser.ParseArguments(["@Test", "Server"]) ==
        SuttyLaunchRequestParser.ParseArguments(["@Test Server"]) &&
        SuttyLaunchRequestParser.ParseArguments(["@Test", "-P", "2222"]) is
            { SavedHostReference: "Test", Overrides.Port: 2222 }, "unquoted session name");
    foreach (var option in new[] { "-2", "-a", "-x", "-C" })
        Assert(SuttyLaunchRequestParser.ParseArguments(["@Production", option]) is
            { Action: SuttyLaunchAction.Invalid, SavedHostReference: "" } &&
            SuttyLaunchRequestParser.ParseArguments(["@Production", "-P", "2222", option]).Action ==
                SuttyLaunchAction.Invalid &&
            SuttyLaunchRequestParser.ParseArguments(["@Production " + option]).SavedHostReference ==
                "Production " + option &&
            SuttyLaunchRequestParser.ParseArguments(["-load", "Production", option]) is
                { Action: SuttyLaunchAction.LoadSshProfile, SavedHostReference: "Production", Overrides: null },
            "leading session name never shortened by " + option);
    var keyFile = Path.Combine(scratch, "한 글", "test.ppk");
    var exe = Path.Combine(scratch, "putty.exe");
    SuttyLaunchRequest Launch(params string[] arguments) =>
        SuttyLaunchRequestParser.ParseForExecutable(exe, arguments);
    void Reject(params string[] arguments)
    {
        var result = Launch(arguments);
        Assert(result.Action == SuttyLaunchAction.Invalid && result.Target == null &&
            !result.ToString().Contains("sentinel"), "invalid external request is redacted");
    }
    Assert(Launch("demo@server").Mode == SessionMode.Integrated, "rename alone has no effect");
    // Neither name has a .role file. No network or actual cloud credentials are needed.
    var pem = Path.Combine(scratch, "한 글", "cloud key.pem");
    foreach (var executable in new[] { Path.Combine(scratch, "sutty.exe"), exe })
    {
        Assert(SuttyLaunchRequestParser.ParseForExecutable(executable,
            ["-ssh", "ec2-user@vm.example.org", "-i", pem]) is
            { Action: SuttyLaunchAction.OpenSsh, Mode: SessionMode.Integrated,
              Target: { Host: "vm.example.org", Username: "ec2-user", Port: 22,
                        AuthMethod: SshAuthMethod.PublicKey, KeyPath: var selected } } && selected == pem,
            "direct DNS target and default SSH port with a PEM path");
        Assert(SuttyLaunchRequestParser.ParseForExecutable(executable,
            ["-ssh", "192.0.2.10", "-l", "ubuntu", "-P", "2222", "-i", keyFile]) is
            { Action: SuttyLaunchAction.OpenSsh, Mode: SessionMode.Integrated,
              Target: { Host: "192.0.2.10", Username: "ubuntu", Port: 2222,
                        AuthMethod: SshAuthMethod.PublicKey, KeyPath: var ppk } } && ppk == keyFile,
            "direct IP target with separate username, port and PPK path");
    }
    File.WriteAllText(exe + ".role", "ssh");
    Assert(Launch("-ssh", "demo@server", "-P", "2222") is
        { Mode: SessionMode.TerminalOnly, Target: { Username: "demo", Host: "server", Port: 2222 } }, "terminal role");
    Assert(Launch("-l", "demo", "-i", keyFile, "server").Target?.KeyPath == keyFile, "terminal key path");
    Assert(Launch("-ssh", "-2", "-a", "-x", "-C", "demo@server", "2222") is
        { Mode: SessionMode.TerminalOnly, Target: { Username: "demo", Host: "server", Port: 2222 } },
        "terminal role positional port");
    Reject("@demo");
    Reject("@demo", "server");
    Reject("-load", "demo", "-2");
    Assert(Launch("server", "-pw", "sentinel") is { ErrorCode: "PASSWORD_OPTION", ArgumentNumber: 2 }, "password option position");
    Assert(Launch("-P", "65536", "server").ErrorCode == "INVALID_PORT", "invalid SSH port");
    Assert(Launch("-P").ErrorCode == "OPTION_VALUE", "missing option value");
    Reject("-sentinel");
    Assert(Launch("-sentinel").ErrorCode == "UNKNOWN_OPTION", "unknown option");
    Assert(Launch("server", "0") is { ErrorCode: "INVALID_PORT", ArgumentNumber: 2 } &&
        Launch("-ssh", "server", "65536") is { ErrorCode: "INVALID_PORT", ArgumentNumber: 3 } &&
        Launch("server", "port") is { ErrorCode: "INVALID_PORT", ArgumentNumber: 2 },
        "invalid positional port position");
    Assert(Launch("server", "22", "-P", "2222") is { ErrorCode: "DUPLICATE_OPTION", ArgumentNumber: 3 } &&
        Launch("server", "-P", "22", "2222") is { ErrorCode: "DUPLICATE_OPTION", ArgumentNumber: 4 } &&
        Launch("server", "22", "2222") is { ErrorCode: "DUPLICATE_OPTION", ArgumentNumber: 3 } &&
        Launch("server", "22", "other") is { ErrorCode: "EXTRA_ARGUMENT", ArgumentNumber: 3 } &&
        Launch("-P", "0", "server") is { ErrorCode: "INVALID_PORT", ArgumentNumber: 2 },
        "duplicate port position");
    Reject();
    Reject("-load", "demo");
    Reject("-m", "file", "server");
    Reject("sftp://server");
    Reject("-pw", "sentinel", "server");
    Reject("server", "-pwfile", "sentinel");
    File.WriteAllText(exe + ".role", "sftp");
    Assert(Launch("sftp://demo@server:2222/한 글%20%ED%95%9C+/") is
        { Mode: SessionMode.SftpOnly, InitialRemotePath: "/한 글 한+/",
          Target: { Username: "demo", Host: "server", Port: 2222 } }, "SFTP URL");
    Assert(Launch("sftp://[::1]").Target is { Host: "::1", Username: "", Port: 22 }, "IPv6 host");
    Assert(Launch("sftp://u:sentinel@server").ErrorCode == "SFTP_LOGIN", "SFTP credentials");
    Assert(Launch("sftp://server:0").ErrorCode == "INVALID_PORT", "SFTP port");
    Reject("-ssh", "server");
    Reject("-ssh", "-2", "-a", "-x", "-C", "demo@server", "2222");
    Reject("sftp://server", "-pwfile", "sentinel");
    foreach (var invalid in new[] { "ftp://host", "sftp://u:sentinel@server", "sftp://u%3Asentinel@server",
        "sftp://@host", "sftp://host:", "sftp://host:0", "sftp://host:65536", "sftp://host/%00",
        "sftp://host/%ff", "sftp://host/%2e%2e", "sftp://host/%", "sftp://host/?sentinel" })
        Reject(invalid);
    File.WriteAllText(exe + ".role", "ssh sftp");
    Reject("server");
    File.Delete(exe + ".role");
    Assert(Launch("server").Mode == SessionMode.Integrated, "role removal restores normal CLI");

    // Without a .role file an sftp:// address is recognised on its own.
    Assert(Launch("sftp://demo@192.0.2.10:13000") is
        { Mode: SessionMode.SftpOnly, InitialRemotePath: "/",
          Target: { Username: "demo", Host: "192.0.2.10", Port: 13000, CommandFile: "" } }, "integrated SFTP URL");
    Assert(Launch("SFTP://192.0.2.10/var/log/") is
        { Mode: SessionMode.SftpOnly, InitialRemotePath: "/var/log/",
          Target: { Username: "", Host: "192.0.2.10", Port: 22 } }, "integrated SFTP URL default port and path");
    Assert(Launch("sftp://192.0.2.10:0").ErrorCode == "INVALID_PORT", "integrated SFTP URL port");
    Assert(Launch("sftp://192.0.2.10", "-P", "22").ErrorCode == "SFTP_FORMAT", "integrated SFTP URL extra argument");
    Reject("sftp://192.0.2.10", "-pw", "sentinel");
    Reject("sftp://192.0.2.10/?sentinel");
    // Only the first argument selects SFTP. Elsewhere the text keeps its old meaning.
    Assert(Launch("-load", "sftp://name") is
        { Action: SuttyLaunchAction.LoadSshProfile, SavedHostReference: "sftp://name" }, "SFTP-like session name");
    Reject("-ssh", "sftp://demo@192.0.2.10");
    Assert(Launch("demo@192.0.2.10", "-P", "13000") is
        { Mode: SessionMode.Integrated, Target: { Username: "demo", Port: 13000 } }, "SSH arguments unchanged");

    var keyed = SuttyLaunchRequestParser.ParseArguments(["-i", keyFile, "server", "-l", "admin", "-noagent"]);
    Assert(keyed.Target?.KeyPath == keyFile && keyed.Target.Username == "admin", "single argv key path");
    Assert(SuttyLaunchRequestParser.Parse("-load \"Test Server\"") ==
        SuttyLaunchRequestParser.ParseArguments(["@Test Server"]) &&
        SuttyLaunchRequestParser.Parse("@Test").Action == SuttyLaunchAction.LoadSshProfile, "SSH saved aliases");
    Assert(SuttyLaunchRequestParser.ParseArguments(["-ssh", "user@server", "-T", "-m", keyFile])
        .Target?.CommandFile == keyFile, "non-PTY command file");
    Assert(SuttyLaunchRequestParser.ParseArguments(["server", "-t", "-m", keyFile]).Action ==
        SuttyLaunchAction.Invalid, "PTY exec cannot silently become shell input");
    var launchPin = "SHA256:" + Convert.ToBase64String(new byte[32]).TrimEnd('=');
    Assert(SuttyLaunchRequestParser.ParseArguments(["server", "-hostkey", launchPin]).Target?.RequiredHostKey
        == launchPin, "SHA256 target pin");
    var rules = SuttyLaunchRequestParser.Parse("-L 8080:web:80 server -R 2022:localhost:22 -D 1080").Target?.Forwardings;
    Assert(rules is [{ DestinationPort: 80 }, { BindPort: 2022 }, { BindPort: 1080 }] &&
        rules.All(r => r.BindHost == "127.0.0.1"), "loopback forwards");
    foreach (var invalid in new[] { "-pw secret server", "-pwfile secret server", "server -P 0",
        "server -P 65536", "server -P 22 -P 2222", "user@host -l admin", "-ssh -ssh server",
        "host other", "user:secret@host", "a@b@c", "server -agent -noagent", "server -i //host/key",
        "-load test other", "-load a @b", "@test -m file", "-load host -P 0",
        "host -hostkey abc", "host -m file:stream", "host -T",
        "host 22 2222", "host 22 -P 22", "host -P 22 22", "host 0", "host 65536", "host 2222x",
        "-load test 22", "@test server -P 22", "host -1", "host -A", "host -X", "host -2 -2",
        "ssh://host", "host -N", "host -v", "-D 0 host", "host -L 0.0.0.0:8080:web:80",
        "host -L 8080:web:80 -D 8080", "host -R 22:host:0", "[foo]", "host:22", "127.1" })
    {
        var rejected = SuttyLaunchRequestParser.Parse(invalid);
        Assert(rejected.Action == SuttyLaunchAction.Invalid && rejected.Target == null &&
            rejected.SavedHostReference == "", "invalid SSH invocation retains no supplied values");
    }
    var launchById = SuttyLaunchRequestParser.Parse("--host saved-host-42");
    Assert(launchById.Action == SuttyLaunchAction.OpenSavedHost &&
           launchById.SavedHostReference == "saved-host-42",
        "command line opens a Saved Host id");
    var launchByName = SuttyLaunchRequestParser.Parse("--host=\"Production API\"");
    Assert(launchByName.Action == SuttyLaunchAction.OpenSavedHost &&
           launchByName.SavedHostReference == "Production API",
        "command line accepts a quoted exact Saved Host name");
    Assert(SuttyLaunchRequestParser.Parse("--host server --password secret").Action ==
           SuttyLaunchAction.Invalid,
        "command line rejects credential arguments");
    Assert(SuttyLaunchRequestParser.Parse("--host \"unfinished").Action ==
           SuttyLaunchAction.Invalid,
        "command line rejects unterminated quotes");

    Assert(DatabaseUsage.Read().Total == 0 && !File.Exists(Db.PathOverride), "usage does not create a missing database");
    Assert(HostHistoryStore.GetRecent().Count == 0, "new history store has no bundled rows");

    var commandChanges = 0;
    EventHandler commandChanged = (_, _) => commandChanges++;
    CommandStore.Changed += commandChanged;
    var commandTemplate = CommandStore.Add("Health", "uptime");
    Assert(commandChanges == 1 && CommandStore.GetAll().Single().Id == commandTemplate.Id,
        "adding a command notifies all command views");
    CommandStore.IncrementUsage(commandTemplate.Id);
    Assert(commandChanges == 2 && CommandStore.GetAll().Single().UsageCount == 1,
        "command usage reorder notifies all command views");
    var undoCommand = CommandStore.DeleteWithUndo(commandTemplate.Id);
    Assert(commandChanges == 3 && CommandStore.GetAll().Count == 0,
        "deleting a command notifies all command views");
    CommandStore.Changed -= commandChanged;
    undoCommand();
    var restoredCommand = CommandStore.GetAll().Single();
    Assert(restoredCommand.Id == commandTemplate.Id && restoredCommand.CommandText == "uptime" &&
        restoredCommand.UsageCount == 1 && restoredCommand.LastUsedAt.HasValue, "undo restores the deleted row and usage");
    CommandStore.Delete(restoredCommand.Id);
    var library = CommandStore.GetLibrary();
    Assert(library.Count >= 20 && library.All(item => item.Id < 0) &&
        library.Select(item => item.Id).Distinct().Count() == library.Count && CommandStore.GetAll().Count == 0,
        "built-in Linux commands are available without populating the user store");
    var grep = library.Single(item => item.CommandText.StartsWith("ps -ef | grep -i", StringComparison.Ordinal));
    Assert(LinuxCommands.TryExpand(grep, new Dictionary<int, string> { [1] = "O'Brien" }, out var search) &&
        search == "ps -ef | grep -i -- 'O'\\''Brien'", "built-in search passes one literal argument");
    var createVolume = library.Single(item => item.Id == LinuxCommands.CreateVolume);
    Assert(!LinuxCommands.TryExpand(createVolume, new Dictionary<int, string>(), out _) &&
        LinuxCommands.TryExpand(createVolume, new Dictionary<int, string> { [1] = "data", [2] = "10G", [3] = "vg0" }, out var createText) &&
        createText == "lvcreate -n 'data' -L '10G' 'vg0'", "volume creation requires all three arguments");
    CommandStore.IncrementUsage(grep.Id);
    Assert(CommandStore.GetLibrary().First().UsageCount == 1, "built-in usage is tracked separately");
    var undoBuiltin = CommandStore.DeleteWithUndo(grep.Id);
    Assert(!CommandStore.GetLibrary().Any(item => item.Id == grep.Id), "removed defaults stay dismissed");
    undoBuiltin();
    Assert(CommandStore.GetLibrary().Single(item => item.Id == grep.Id).UsageCount == 1 &&
        CommandStore.GetAll().Count == 0, "undo restores a default without creating a user template");
    CommandStore.Delete(grep.Id);
    var personal = CommandStore.Add("Personal uptime", "uptime");
    Assert(CommandStore.GetLibrary().Single(item => item.CommandText == "uptime").Id == personal.Id,
        "personal templates take precedence over defaults");
    CommandStore.Delete(personal.Id);

    LauncherStoreSelfTests.Run(Assert, scratch);
    BastionConnectionTests.Run(Assert, scratch);
    PersonalHostRouteTests.Run(Assert, scratch);
    TelnetLaunchTests.Run(Assert, scratch);

    HostHistoryStore.SetPinned(
        "legacy.example",
        "Legacy host",
        true,
        "operator",
        2222,
        "PublicKey",
        @"C:\keys\legacy.key",
        ["legacy"]);

    SharingTests.SeedPreviousHostSchema();
    HostProfileStore.EnsureInitialized();
    SharingTests.VerifyPreviousHostMigration(Assert);
    var migrated = HostProfileStore.GetAll().Single();
    Assert(migrated.Host == "legacy.example", "legacy saved host migration");
    Assert(migrated.IsFavorite, "legacy favorite migration");
    using (var connection = Db.Open())
    using (var migration = connection.CreateCommand())
    {
        migration.CommandText = "SELECT COUNT(*) FROM storage_migrations WHERE id = 'host_profiles_from_legacy_pins_v1'";
        Assert(Convert.ToInt32(migration.ExecuteScalar()) == 1, "legacy migration is versioned");
    }

    var created = HostProfileStore.Save(new HostProfileDraft
    {
        DisplayName = "Production API",
        Host = "api.example",
        Port = 22,
        Username = "admin",
        AuthMethod = "Password",
        Tags = ["api", "production"],
        GroupName = "Platform",
        Environment = HostEnvironments.Production,
        IsFavorite = true,
        CredentialId = "opaque-reference",
        Route = new HostRouteProfile
        {
            Id = "corp-jump",
            Type = "SshJump",
            Host = "jump.example",
            Port = 22,
            Username = "gateway",
            AuthMethod = "Agent",
            ProxyDns = true,
            DisableDirect = true,
        },
        Tunnels =
        [
            new HostTunnelProfile
            {
                Type = "Local",
                BindHost = "127.0.0.1",
                BindPort = 15432,
                DestinationHost = "db.internal",
                DestinationPort = 5432,
            },
        ],
    });
    Assert(created.Id.Length == 32, "saved profile id");
    Assert(created.CredentialId == "opaque-reference", "opaque credential reference");
    Assert(HostProfileStore.GetById(created.Id)?.DisplayName == "Production API",
        "saved profile reload");
    Assert(created.Route.Type == "SshJump" && created.Route.Host == "jump.example",
        "saved profile route reload");
    Assert(created.Route.State == SavedRouteState.Valid && created.Route.CanConnect,
        "valid saved route is connectable");
    Assert(created.Route.DisableDirect, "saved profile strict route policy reload");
    Assert(created.Tunnels.Single().DestinationPort == 5432,
        "saved profile tunnel reload");

    using (var connection = Db.Open())
    using (var legacyRoute = connection.CreateCommand())
    {
        legacyRoute.CommandText = "UPDATE host_profiles SET route_json = $route WHERE id = $id";
        legacyRoute.Parameters.AddWithValue("$id", created.Id);
        legacyRoute.Parameters.AddWithValue("$route", """
            {"id":"legacy-proxy","type":"Socks5","host":"proxy.example","port":1080,"username":"proxy-user","authMethod":"Password","proxyDns":true,"enterpriseMode":true}
            """);
        Assert(legacyRoute.ExecuteNonQuery() == 1, "legacy strict route fixture update");
    }

    var migratedStrictRoute = HostProfileStore.GetById(created.Id)!;
    Assert(migratedStrictRoute.Route.Type == "Socks5" &&
           migratedStrictRoute.Route.DisableDirect,
        "legacy route flag migrates to strict route policy");

    var updated = HostProfileStore.Save(new HostProfileDraft
    {
        DisplayName = "Production API updated",
        Host = "api.example",
        Port = 2202,
        Username = "admin",
        AuthMethod = "PublicKey",
        PrivateKeyPath = @"C:\keys\api.key",
        Tags = ["api"],
        GroupName = "Platform",
        Environment = HostEnvironments.Production,
        CredentialId = "opaque-reference-2",
        Route = migratedStrictRoute.Route,
        Tunnels = created.Tunnels,
    }, created.Id);
    Assert(updated.Port == 2202 && updated.AuthMethod == "PublicKey", "saved profile update");
    using (var connection = Db.Open())
    using (var storedRoute = connection.CreateCommand())
    {
        storedRoute.CommandText = "SELECT route_json FROM host_profiles WHERE id = $id";
        storedRoute.Parameters.AddWithValue("$id", created.Id);
        var routeJson = Convert.ToString(storedRoute.ExecuteScalar()) ?? "";
        Assert(routeJson.Contains("\"disableDirect\":true", StringComparison.Ordinal),
            "strict route policy uses the current persisted field");
        Assert(!routeJson.Contains("\"enterpriseMode\"", StringComparison.Ordinal),
            "legacy route field is not written back");
        Assert(!routeJson.Contains("\"state\"", StringComparison.Ordinal) &&
               !routeJson.Contains("\"errorCode\"", StringComparison.Ordinal) &&
               !routeJson.Contains("\"sourceType\"", StringComparison.Ordinal),
            "derived route diagnostics are not persisted");
    }

    using (var connection = Db.Open())
    using (var unsupportedRoute = connection.CreateCommand())
    {
        unsupportedRoute.CommandText = "UPDATE host_profiles SET route_json = $route WHERE id = $id";
        unsupportedRoute.Parameters.AddWithValue("$id", created.Id);
        unsupportedRoute.Parameters.AddWithValue("$route", """
            {"id":"retired-route","type":"RetiredGateway","host":"gateway.example","port":22}
            """);
        Assert(unsupportedRoute.ExecuteNonQuery() == 1, "unsupported saved route fixture update");
    }

    var blockedUnsupportedRoute = HostProfileStore.GetById(created.Id)!;
    Assert(blockedUnsupportedRoute.Route.Type == "Direct" &&
           blockedUnsupportedRoute.Route.DisableDirect &&
           blockedUnsupportedRoute.Route.State == SavedRouteState.Unsupported &&
           blockedUnsupportedRoute.Route.ErrorCode == SavedRouteErrorCodes.Unsupported &&
           blockedUnsupportedRoute.Route.SourceType == "RetiredGateway" &&
           !blockedUnsupportedRoute.Route.CanConnect,
        "unsupported saved route fails closed with a recoverable diagnostic");
    AssertThrows<ArgumentException>(() => HostProfileStore.Save(new HostProfileDraft
    {
        DisplayName = updated.DisplayName,
        Host = updated.Host,
        Port = updated.Port,
        Username = updated.Username,
        AuthMethod = updated.AuthMethod,
        PrivateKeyPath = updated.PrivateKeyPath,
        Tags = updated.Tags,
        GroupName = updated.GroupName,
        Environment = updated.Environment,
        CredentialId = updated.CredentialId,
        Route = blockedUnsupportedRoute.Route,
        Tunnels = updated.Tunnels,
    }, updated.Id), "an invalid saved route cannot be written back without repair");

    using (var connection = Db.Open())
    using (var corruptRoute = connection.CreateCommand())
    {
        corruptRoute.CommandText = "UPDATE host_profiles SET route_json = $route WHERE id = $id";
        corruptRoute.Parameters.AddWithValue("$id", created.Id);
        corruptRoute.Parameters.AddWithValue("$route", "{not-json");
        Assert(corruptRoute.ExecuteNonQuery() == 1, "corrupt saved route fixture update");
    }

    var blockedCorruptRoute = HostProfileStore.GetById(created.Id)!;
    Assert(blockedCorruptRoute.Route.Type == "Direct" &&
           blockedCorruptRoute.Route.DisableDirect &&
           blockedCorruptRoute.Route.State == SavedRouteState.Corrupt &&
           blockedCorruptRoute.Route.ErrorCode == SavedRouteErrorCodes.Corrupt &&
           !blockedCorruptRoute.Route.CanConnect,
        "corrupt saved route fails closed with a distinct diagnostic");

    HostProfileStore.SetFavorite(created.Id, true);
    HostProfileStore.MarkConnected(created.Id);
    var marked = HostProfileStore.GetById(created.Id)!;
    Assert(marked.IsFavorite && marked.LastConnectedAtUtc is not null, "favorite and last connected");

    var openSsh = HostProfileImportService.ParseOpenSsh("""
        Host app-prod
          HostName 10.10.0.12
          User deploy
          Port 2222
          IdentityFile ~/.ssh/id_ed25519
          ProxyJump gateway@jump.example:2200
          LocalForward 127.0.0.1:15432 db.internal:5432
          DynamicForward 1080

        Host *.internal
          User ignored
        """);
    var importedOpenSsh = openSsh.Profiles.Single();
    Assert(importedOpenSsh.Host == "10.10.0.12" && importedOpenSsh.Port == 2222,
        "OpenSSH host import");
    Assert(importedOpenSsh.Route.Type == "SshJump" && importedOpenSsh.Route.Port == 2200,
        "OpenSSH ProxyJump import");
    Assert(importedOpenSsh.Tunnels?.Count() == 2,
        "OpenSSH local and dynamic forwarding import");
    Assert(openSsh.Warnings.Any(item => item.Contains("Wildcard", StringComparison.Ordinal)),
        "OpenSSH wildcard hosts are reported and skipped");

    var openSshDefaults = HostProfileImportService.ParseOpenSsh("""
        Host *
          User shared-user
          Port 2200
        Host * !blocked
          IdentityFile C:\Keys\shared.ppk
        Host prod-api
          HostName prod.example
        Host blocked
          HostName blocked.example
          PreferredAuthentications password
        """);
    var defaultedProfile = openSshDefaults.Profiles.Single(item => item.DisplayName == "prod-api");
    var negatedProfile = openSshDefaults.Profiles.Single(item => item.DisplayName == "blocked");
    Assert(defaultedProfile.Username == "shared-user" && defaultedProfile.Port == 2200 &&
           defaultedProfile.PrivateKeyPath == @"C:\Keys\shared.ppk",
        "OpenSSH wildcard defaults and Windows key paths are preserved");
    Assert(negatedProfile.AuthMethod == "Password" && negatedProfile.PrivateKeyPath.Length == 0,
        "OpenSSH negated wildcard blocks are respected");

    var openSshJump = HostProfileImportService.ParseOpenSsh("""
        Host bastion
          HostName %h.example.com
          User gate
          Port 2200
          IdentityFile C:\Keys\gate.pem
        Host app
          HostName 10.0.0.5
          User deploy
          ProxyJump bastion
        Host other
          HostName 10.0.0.6
          User deploy
          ProxyJump root@bastion:2222
        Host standard
          HostName 10.0.0.7
          User deploy
          ProxyJump bastion:22
        """).Profiles;
    var jumpByName = openSshJump.Single(item => item.DisplayName == "app").Route;
    Assert(openSshJump.Single(item => item.DisplayName == "bastion").Host == "bastion.example.com",
        "OpenSSH %h in HostName is the host's own name");
    Assert(jumpByName is { Host: "bastion.example.com", Port: 2200, Username: "gate", AuthMethod: "PublicKey",
               PrivateKeyPath: @"C:\Keys\gate.pem" },
        "OpenSSH ProxyJump to another Host block uses that block's address, user, port and key");
    Assert(openSshJump.Single(item => item.DisplayName == "other").Route is
               { Host: "bastion.example.com", Port: 2222, Username: "root" },
        "a user and port written in ProxyJump come first");
    Assert(openSshJump.Single(item => item.DisplayName == "standard").Route is { Port: 22, Username: "gate" },
        "port 22 written in ProxyJump also comes before the Port of the Host block");

    var skipped = new List<string>();
    Assert(HostProfileImportService.ParsePuttySession("Switch", new Dictionary<string, object?>
               { ["HostName"] = "switch.example", ["PortNumber"] = 23, ["Protocol"] = "telnet" }, skipped) is null &&
           HostProfileImportService.ParseSecureCrtSession("Console", """
               S:"Hostname"=console.example
               S:"Protocol Name"=Telnet
               """, warnings: skipped) is null && skipped.Count == 2,
        "Telnet sessions are skipped with a warning instead of becoming SSH hosts");
    Assert(HostProfileImportService.ParsePuttySession("Server", new Dictionary<string, object?>
               { ["HostName"] = "server.example", ["Protocol"] = "ssh" }) is not null &&
           HostProfileImportService.ParseSecureCrtSession("Server", """
               S:"Hostname"=server.example
               S:"Protocol Name"=SSH2
               """) is not null, "SSH sessions are still imported");

    var putty = HostProfileImportService.ParsePuttySession("Legacy API",
        new Dictionary<string, object?>
        {
            ["HostName"] = "legacy.example",
            ["PortNumber"] = 2201,
            ["UserName"] = "operator",
            ["PublicKeyFile"] = @"C:\keys\legacy.ppk",
            ["ProxyMethod"] = 2,
            ["ProxyHost"] = "proxy.example",
            ["ProxyPort"] = 1080,
            ["PortForwardings"] = "L15432=db.internal:5432,D1080=",
        });
    Assert(putty?.Route.Type == "Socks5" && putty.Tunnels?.Count() == 2,
        "Windows saved-session route and forwarding import");

    var secureCrt = HostProfileImportService.ParseSecureCrtSession("Database", """
        S:"Hostname"=db.example
        D:"[SSH2] Port"=00000016
        S:"Username"=dba
        S:"Identity Filename V2"=C:\keys\db.pem
        """);
    Assert(secureCrt?.Host == "db.example" && secureCrt.Port == 22 &&
           secureCrt.AuthMethod == "PublicKey",
        "INI saved-session host and key import");

    var siteManagerXml = HostProfileImportService.ParseSftpSiteManagerXml("""
        <?xml version="1.0" encoding="UTF-8"?>
        <SftpSiteManager>
          <Servers>
            <Folder>
              <Name>Production</Name>
              <Server>
                <Host>sftp.example</Host>
                <Port>2222</Port>
                <Protocol>1</Protocol>
                <Logontype>1</Logontype>
                <User>deployer</User>
                <Pass>must-not-be-imported</Pass>
                <Keyfile>C:\keys\deploy.ppk</Keyfile>
                <Name>Deploy target</Name>
              </Server>
            </Folder>
            <Server>
              <Host>ftp.example</Host>
              <Port>21</Port>
              <Protocol>0</Protocol>
              <Name>FTP-only</Name>
            </Server>
          </Servers>
        </SftpSiteManager>
        """);
    var importedSiteManager = siteManagerXml.Profiles.Single();
    Assert(importedSiteManager.Host == "sftp.example" && importedSiteManager.Port == 2222 &&
           importedSiteManager.AuthMethod == "PublicKey" &&
           importedSiteManager.GroupName == "SFTP Site Manager import / Production",
        "SFTP site-manager import preserves hierarchy and key path");
    Assert(siteManagerXml.Warnings.Any(item => item.Contains("non-SFTP", StringComparison.Ordinal)),
        "FTP entries are never guessed as SSH profiles");

    HostHistoryStore.Append(
        "Production API", "api.example", "admin", 2202, "PublicKey", @"C:\keys\api.key",
        ["api"], "Success", null, 125);
    HostHistoryStore.Append(
        "Production API", "api.example", "admin", 2202, "PublicKey", @"C:\keys\api.key",
        ["api"], "Failed", "SSH.CONNECT.FAILED", 250);
    HostHistoryStore.Append(
        "Production API", "api.example", "admin", 2202, "PublicKey", @"C:\keys\api.key",
        ["api"], "Success", null, 80);
    HostHistoryStore.Append(
        "Build host", "build.example", "builder", 22, "Password", "",
        ["build"], "Success", null, 50);
    HostHistoryStore.Append(
        "Agent host", "agent.example", "agent-user", 22, "Agent", "",
        [], "Failed", "AUTHENTICATION_FAILED", 75);
    HostHistoryStore.Append(
        "MFA host", "mfa.example", "mfa-user", 22, "KeyboardInteractive", "",
        [], "Cancelled", "CONNECTION_CANCELLED", 60);

    var recent = HostHistoryStore.GetRecent(10);
    Assert(recent.Count == 6, "append-only duplicate history");
    Assert(recent.Any(item => item.Outcome == "Failed" && item.ErrorCode == "SSH.CONNECT.FAILED"),
        "failure outcome and diagnostic code");
    Assert(recent.Any(item => item.AuthMethod == "Agent") &&
           recent.Any(item => item.AuthMethod == "KeyboardInteractive"),
        "connection history preserves all four authentication types");
    Assert(recent.All(item => item.DurationMilliseconds is >= 0), "connection duration");

    // Two saved hosts can share a private address behind different jump hosts.
    HostProfile Behind(string id, string jump) => new()
    {
        Id = id, DisplayName = id, Host = "10.0.0.5", Port = 22, Username = "ops",
        Route = new HostRouteProfile { Id = id, Type = "SshJump", Host = jump, Port = 22 },
    };
    HostProfile[] twins = [Behind("east", "jump-east"), Behind("west", "jump-west")];
    HostHistoryStore.Append("west", "10.0.0.5", "ops", 22, outcome: "Success", profileId: "west", routeType: "SshJump");
    HostHistoryStore.Append("typed", "10.0.0.5", "ops", 22, outcome: "Success", routeType: "SshJump");
    HostHistoryStore.Append("typed-direct", "10.0.0.5", "ops", 22, outcome: "Success");
    var routes = HostHistoryStore.GetRecent(10).Where(item => item.Hostname == "10.0.0.5").ToDictionary(item => item.Alias);
    Assert(routes["west"].FindProfile(twins) is ({ Id: "west" }, true), "a recent connection returns to the saved host it used");
    Assert(routes["west"].FindProfile([twins[0]]) is (null, false), "a deleted host is not replaced by another one with its address");
    Assert(routes["typed"].FindProfile(twins) is (null, false), "an unsaved jump route is never replaced by a direct connection");
    Assert(routes["typed-direct"].FindProfile(twins) is (null, true), "an unsaved direct connection stays direct");
    HostHistoryStore.Append("deleted-direct", "10.0.0.5", "ops", 22, outcome: "Success", profileId: "deleted");
    var deletedDirect = HostHistoryStore.GetRecent(1).Single();
    Assert(deletedDirect.FindProfile([]) is (null, true) && deletedDirect.FindProfile(twins) is (null, true),
        "a direct connection stays direct after its saved host was deleted");
    HostHistoryStore.DeleteEntry(deletedDirect.Id);
    Assert(routes["west"].FindProfile([]) is (null, false), "a jump route whose saved host was deleted is never guessed");
    HostProfile savedLater = new() { Id = "later", Host = "10.0.0.5", Port = 22, Username = "ops" };
    Assert(routes["typed-direct"].FindProfile([.. twins, savedLater]) is ({ Id: "later" }, true), "a direct host saved afterwards is found");
    var older = new HostHistoryEntry { Alias = "old", Hostname = "10.0.0.5", Username = "ops" };
    Assert(older.FindProfile(twins) is (null, false) && older.FindProfile([twins[1]]) is ({ Id: "west" }, true) &&
           older.FindProfile([]) is (null, true), "an entry from an earlier version matches only a single saved host");
    foreach (var route in routes.Values) HostHistoryStore.DeleteEntry(route.Id);

    // Telnet shares the store with SSH, but nothing that signs in, routes or tunnels.
    var telnetHost = HostProfileStore.Save(new HostProfileDraft
    {
        LaunchKind = HostProfileStore.TelnetKind, DisplayName = "Console", Host = "10.0.0.5", Port = 2323, Username = "ops",
        AuthMethod = "PublicKey", PrivateKeyPath = "key", CredentialId = "vault", Environment = "Production", Tags = ["lab"],
        Route = new HostRouteProfile { Id = "east", Type = "SshJump", Host = "jump-east", Port = 22 },
    });
    Assert(telnetHost is { IsTelnet: true, IsExternalCommand: false, Port: 2323, Username: "", PrivateKeyPath: "", CredentialId: null } &&
           telnetHost.Route.Type == "Direct" && telnetHost.Environment == HostEnvironments.Production, "a Telnet host keeps its own port and no SSH data");
    var telnetDefault = HostProfileStore.Save(new HostProfileDraft { LaunchKind = HostProfileStore.TelnetKind, Host = "console.example", Port = 0 });
    Assert(telnetDefault.Port == 23, "Telnet has its own default port");
    var moved = HostProfileStore.ToDraft(telnetHost);
    moved.Host = "10.0.0.6";
    Assert(HostProfileStore.Save(moved, telnetHost.Id) is { IsTelnet: true, Host: "10.0.0.6", Port: 2323 } edited && edited.Id == telnetHost.Id,
        "editing changes the same host");
    Assert(HostProfileStore.UpdateOrganization(HostProfileStore.GetById(telnetHost.Id)!, "Console 2", "", [], "") &&
           HostProfileStore.GetById(telnetHost.Id) is { IsTelnet: true, DisplayName: "Console 2" }, "a Telnet host can be renamed");
    HostHistoryStore.Append("c", "10.0.0.5", port: 23, outcome: "Success", telnet: true);
    var telnetEntry = HostHistoryStore.GetRecent(1).Single();
    HostProfile sshTwin = new() { Id = "ssh", Host = "10.0.0.5", Port = 23 };
    Assert(telnetEntry.IsTelnet && telnetEntry.FindProfile([sshTwin]) is (null, true), "a Telnet entry never opens an SSH host");
    HostHistoryStore.DeleteEntry(telnetEntry.Id);
    try { DefinitionSharingService.Export([HostProfileStore.GetById(telnetHost.Id)!], []); throw new Exception("Telnet was shared as SSH"); }
    catch (ArgumentException) { }
    HostProfileStore.Delete(telnetHost.Id);
    HostProfileStore.Delete(telnetDefault.Id);

    var frequent = HostHistoryStore.GetMostFrequent(4);
    Assert(frequent[0].Hostname == "api.example", "frequent host ordering");
    Assert(frequent[0].ConnectionCount == 2, "frequent host counts successful attempts");

    var historyToRemove = recent.Single(item => item.Hostname == "api.example" && item.Outcome == "Failed");
    var remainingHistoryIds = recent.Where(item => item.Id != historyToRemove.Id).Select(item => item.Id).ToHashSet();
    var savedProfileBeforeHistoryDelete = HostProfileStore.GetById(created.Id)!;
    var pinnedBeforeHistoryDelete = HostHistoryStore.GetPinned().Select(item => item.Hostname).ToArray();
    Assert(HostHistoryStore.DeleteEntry(historyToRemove.Id), "explicit history removal deletes the requested attempt");
    Assert(HostHistoryStore.GetRecent(10).Select(item => item.Id).ToHashSet().SetEquals(remainingHistoryIds),
        "history removal preserves every other attempt including duplicate server connections");
    var savedProfileAfterHistoryDelete = HostProfileStore.GetById(created.Id)!;
    Assert(savedProfileAfterHistoryDelete.IsFavorite &&
           savedProfileAfterHistoryDelete.CredentialId == savedProfileBeforeHistoryDelete.CredentialId &&
           savedProfileAfterHistoryDelete.UpdatedAtUtc == savedProfileBeforeHistoryDelete.UpdatedAtUtc &&
           HostHistoryStore.GetPinned().Select(item => item.Hostname).SequenceEqual(pinnedBeforeHistoryDelete),
        "history removal never edits the saved favorite, credential reference, or legacy pins");
    Assert(!HostHistoryStore.DeleteEntry(historyToRemove.Id) && !HostHistoryStore.DeleteEntry(0) &&
           !HostHistoryStore.DeleteEntry(-1) && !HostHistoryStore.DeleteEntry(long.MaxValue) &&
           HostHistoryStore.GetRecent(10).Select(item => item.Id).ToHashSet().SetEquals(remainingHistoryIds),
        "repeated, invalid, or stale history removal cannot delete another row");

    Assert(HostProfileStore.Delete(created.Id), "saved profile delete");
    Assert(HostProfileStore.GetById(created.Id) is null, "deleted profile stays deleted");

    SharingTests.Run(Assert);
    DatabaseResetSelfTests.Run(Assert, scratch);
    Console.WriteLine("Saved-host and connection-history self-tests passed.");
}
finally
{
    Db.PathOverride = null;
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    Directory.Delete(scratch, recursive: true);
}

static void Assert(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException($"Self-test failed: {name}.");
}

static void AssertThrows<TException>(Action action, string name)
    where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"Self-test failed: {name}.");
}
