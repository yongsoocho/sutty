using sutty.Command;

internal static class PuttySessionLookupTests
{
    public static void CheckWindowsFixtures()
    {
        static HostProfile Load(string name, string option = "") =>
            PuttySessionLookup.Find(name, SuttyLaunchRequestParser.Parse($"{option} @{name}".Trim()).Overrides)
            ?? throw new InvalidDataException($"Missing fixture {name}");

        if (Load("SuttyPassword") is not { AuthMethod: "Password", TryAgentBeforePassword: true } ||
            Load("SuttyAgent") is not { Username: "agent-user", TryAgentBeforePassword: true } ||
            Load("SuttyAgent", "-agent") is not { AuthMethod: "Agent", TryAgentBeforePassword: false } ||
            Load("SuttyAgent", "-noagent") is not { AuthMethod: "Password", TryAgentBeforePassword: false } ||
            Load("SuttyKey") is not { AuthMethod: "PublicKey", PrivateKeyPath: @"C:\test.ppk", TryAgentBeforePassword: false } ||
            Load("SuttyAuto").Route is not { Type: "Socks4", Host: "proxy.example", DisableDirect: true, ProxyDns: false })
            throw new InvalidOperationException("PuTTY saved session mapping mismatch.");
        foreach (var name in new[] { "SuttyBypass", "SuttyRemote" })
        {
            try { PuttySessionLookup.Find(name, null); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException($"Expected rejection of {name}");
        }
        Console.WriteLine("PuTTY 0.83 HKCU authentication and proxy profiles passed.");
    }

    public static void Run()
    {
        static void Check(bool pass)
        {
            if (!pass) throw new InvalidOperationException("Saved session launch contract failed.");
        }
        static void Reject(Action lookup)
        {
            try { lookup(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Unsafe saved session accepted.");
        }

        Check(PuttySessionLookup.Match("한 글%", ["other", "%ED%95%9C%20%EA%B8%80%25"]) ==
            "%ED%95%9C%20%EA%B8%80%25");
        Check(PuttySessionLookup.Match("a%20b", ["a%2520b"]) == "a%2520b");
        Reject(() => PuttySessionLookup.Match("Test Host", ["Test%20Host", "TEST HOST"]));
        var data = new Dictionary<string, object>
        {
            ["Protocol"] = "ssh", ["ProxyMethod"] = 0, ["HostName"] = "[2001:db8::1]",
            ["PortNumber"] = 2200, ["UserName"] = "operator", ["TryAgent"] = 1,
            ["PortForwardings"] = "L8022=server:22,R127.0.0.1:9900=localhost:8080,D1080=",
        };
        HostProfile Read(SshProfileOverrides? changes = null) => PuttySessionLookup.Read("test", field =>
        {
            Check(field is not ("Password" or "ProxyPassword" or "Passphrase" or "ProxyTelnetCommand"));
            return data.GetValueOrDefault(field);
        }, changes);
        Check(Read() is { Host: "2001:db8::1", Id: "", CredentialId: null, Port: 2200, AuthMethod: "Password",
            TryAgentBeforePassword: true,
            Tunnels: [{ Type: "Local" }, { Type: "Remote" }, { Type: "Dynamic" }] });
        data.Remove("TryAgent");
        Check(Read().TryAgentBeforePassword);
        data["TryAgent"] = 0;
        Check(Read() is { AuthMethod: "Password", TryAgentBeforePassword: false });
        var agent = SuttyLaunchRequestParser.Parse("-agent @test").Overrides;
        var noAgent = SuttyLaunchRequestParser.Parse("-noagent @test").Overrides;
        Check(Read(agent) is { AuthMethod: "Agent", TryAgentBeforePassword: false });
        data["TryAgent"] = 1;
        data["PublicKeyFile"] = Path.GetFullPath("key");
        Check(Read() is { AuthMethod: "PublicKey", TryAgentBeforePassword: false });
        Check(Read(noAgent).AuthMethod == "PublicKey");
        Check(Read(agent) is { AuthMethod: "Agent", PrivateKeyPath: "" });
        data.Remove("PublicKeyFile");
        var request = SuttyLaunchRequestParser.ParseArguments(["-ssh", "-P", "2222", "-load", "test",
            "-l", "ops", "-i", "한 글/key", "-noagent", "-t"]);
        var profile = Read(request.Overrides);
        Check(profile is { Port: 2222, Username: "ops", AuthMethod: "PublicKey" } &&
            profile.PrivateKeyPath == Path.GetFullPath("한 글/key") && Read().Port == 2200);
        Check(Read(noAgent) is { AuthMethod: "Password", TryAgentBeforePassword: false });
        Check(SuttyLaunchRequestParser.ParseArguments(["server", "-m", "test file"]).Target?.CommandFile ==
            Path.GetFullPath("test file"));
        foreach (var (field, value) in new (string, object)[]
        {
            ("ProxyMethod", 5), ("Protocol", "telnet"), ("ProxyMethod", "0"), ("SshNoShell", 1),
            ("NoPTY", 1), ("RemoteCommand", "unsafe"), ("SSHManualHostKeys", "key"),
            ("HostName", "other@server"), ("PortNumber", 65536), ("UserName", "a:b"),
            ("PortForwardings", "L0.0.0.0:80=localhost:80"), ("PortForwardings", "D80=,L80=a:22"),
            ("PublicKeyFile", "relative"), ("AgentFwd", 1), ("AuthPlugin", "plugin"), ("TryAgent", 2)
        })
        {
            var saved = data.GetValueOrDefault(field);
            data[field] = value;
            Reject(() => Read());
            if (saved == null) data.Remove(field);
            else data[field] = saved;
        }
        data["ProxyMethod"] = 2;
        Reject(() => Read());
        data["ProxyHost"] = "proxy.example";
        data["ProxyPort"] = 1080;
        Check(Read().Route is { Type: "Socks5", DisableDirect: true, ProxyDns: true, Port: 1080 });
        data["ProxyDNS"] = 0;
        Reject(() => Read());
        foreach (int method in new[] { 2, 3 })
        foreach (var host in new[] { "LOCALHOST", "localhost.", "127.0.0.2", "[::1]", "::ffff:127.0.0.1" })
        {
            data["HostName"] = host;
            data["ProxyMethod"] = method;
            data["ProxyDNS"] = 1;
            data.Remove("ProxyLocalhost");
            Reject(() => Read());
            data["ProxyLocalhost"] = 0;
            Reject(() => Read());
            data["ProxyLocalhost"] = 1;
            Check(Read().Route is { DisableDirect: true, ProxyDns: true });
            data["ProxyLocalhost"] = 2;
            Reject(() => Read());
        }
        data["ProxyMethod"] = 1;
        data["ProxyLocalhost"] = 0;
        foreach (var host in new[] { "127.0.0.1", "example.org", "::1", "2001:db8::2" })
        {
            data["HostName"] = host;
            Reject(() => Read());
        }
        data["HostName"] = "127.0.0.1";
        data["ProxyLocalhost"] = 1;
        Check(Read().Route is { Type: "Socks4", DisableDirect: true, ProxyDns: false });
        data["ProxyDNS"] = 2;
        Reject(() => Read());
        data["HostName"] = "example.org";
        Reject(() => Read());
    }
}
