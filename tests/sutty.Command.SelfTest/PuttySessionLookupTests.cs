using sutty.Command;

internal static class PuttySessionLookupTests
{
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
        Check(Read() is { Host: "2001:db8::1", Id: "", CredentialId: null, Port: 2200, AuthMethod: "Agent",
            Tunnels: [{ Type: "Local" }, { Type: "Remote" }, { Type: "Dynamic" }] });
        var request = SuttyLaunchRequestParser.ParseArguments(["-ssh", "-P", "2222", "-load", "test",
            "-l", "ops", "-i", "한 글/key", "-noagent", "-t"]);
        var profile = Read(request.Overrides);
        Check(profile is { Port: 2222, Username: "ops", AuthMethod: "PublicKey" } &&
            profile.PrivateKeyPath == Path.GetFullPath("한 글/key") && Read().Port == 2200);
        Check(Read(SuttyLaunchRequestParser.Parse("-noagent @test").Overrides).AuthMethod == "Password");
        Check(SuttyLaunchRequestParser.ParseArguments(["server", "-m", "test file"]).Target?.CommandFile ==
            Path.GetFullPath("test file"));
        foreach (var (field, value) in new (string, object)[]
        {
            ("ProxyMethod", 5), ("Protocol", "telnet"), ("ProxyMethod", "0"), ("SshNoShell", 1),
            ("NoPTY", 1), ("RemoteCommand", "unsafe"), ("SSHManualHostKeys", "key"),
            ("HostName", "other@server"), ("PortNumber", 65536), ("UserName", "a:b"),
            ("PortForwardings", "L0.0.0.0:80=localhost:80"), ("PortForwardings", "D80=,L80=a:22"),
            ("PublicKeyFile", "relative"), ("AgentFwd", 1), ("AuthPlugin", "plugin")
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
    }
}
