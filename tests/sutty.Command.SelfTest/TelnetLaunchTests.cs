using sutty.Command;
using sutty.Core.Models;

/// <summary>
/// Telnet launch arguments. Every value is synthetic: reserved documentation
/// names and addresses, made-up ports and a sentinel in place of any secret.
/// </summary>
internal static class TelnetLaunchTests
{
    public static void Run(Action<bool, string> assert, string directory)
    {
        var exe = Path.Combine(directory, "telnet-launch", "terminal.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        SuttyLaunchRequest Launch(params string[] arguments) =>
            SuttyLaunchRequestParser.ParseForExecutable(exe, arguments);

        void Opens(string host, int port, string user, params string[][] forms)
        {
            foreach (var form in forms)
                assert(Launch(form) is
                    {
                        Action: SuttyLaunchAction.OpenTelnet, Mode: SessionMode.TerminalOnly, Target: null,
                        SavedHostReference: "", Overrides: null, ErrorCode: "",
                    } request && request.Telnet == new TelnetLaunchTarget(host, port, user),
                    "Telnet target from: " + string.Join(' ', form));
        }

        void Rejects(string code, int number, params string[] arguments)
        {
            var result = Launch(arguments);
            assert(result.Action == SuttyLaunchAction.Invalid && result.ErrorCode == code &&
                result.ArgumentNumber == number && result.Telnet == null && result.Target == null &&
                result.SavedHostReference == "" && !result.ToString().Contains("sentinel"),
                $"Telnet rejection {code}@{number} from: {string.Join(' ', arguments)}" +
                $" (was {result.ErrorCode}@{result.ArgumentNumber})");
        }

        void Shared()
        {
            // Spellings of one destination must produce one identical request.
            Opens("console.example", 23, "",
                ["-telnet", "console.example"],
                ["telnet://console.example"],
                ["telnet://console.example/"],
                ["TELNET://console.example/"],
                ["-telnet", "telnet://console.example/"],
                ["-telnet", "console.example", "23"],
                ["telnet://console.example:23"]);
            Opens("console.example", 2323, "",
                ["-telnet", "console.example", "2323"],
                ["-telnet", "-P", "2323", "console.example"],
                ["-telnet", "console.example", "-P", "2323"],
                ["-P", "2323", "-telnet", "console.example"],
                ["console.example", "-telnet", "2323"],
                ["telnet://console.example:2323/"],
                ["Telnet://console.example:2323"],
                ["telnet://console.example", "-P", "2323"],
                ["-P", "2323", "telnet://console.example/"]);
            Opens("2001:db8::1", 2323, "",
                ["-telnet", "[2001:db8::1]", "2323"],
                ["-telnet", "2001:db8::1", "-P", "2323"],
                ["telnet://[2001:db8::1]:2323/"],
                ["telnet://[2001:db8::1]", "-P", "2323"]);
            Opens("2001:db8::1", 23, "", ["telnet://[2001:db8::1]"], ["-telnet", "[2001:db8::1]"]);
            Opens("192.0.2.10", 1, "", ["-telnet", "192.0.2.10", "1"], ["telnet://192.0.2.10:1/"]);
            Opens("192.0.2.10", 65535, "", ["-telnet", "192.0.2.10", "65535"], ["telnet://192.0.2.10:65535"]);
            // The username is carried as a hint only.
            Opens("console.example", 23, "demo",
                ["-telnet", "demo@console.example"],
                ["-telnet", "-l", "demo", "console.example"],
                ["-l", "demo", "telnet://console.example/"]);
            Opens("2001:db8::1", 2323, "demo",
                ["-telnet", "demo@[2001:db8::1]", "2323"],
                ["-telnet", "-l", "demo", "-P", "2323", "[2001:db8::1]"],
                ["-telnet", "[2001:db8::1]", "2323", "-l", "demo"]);

            Rejects("INVALID_PORT", 3, "-telnet", "console.example", "0");
            Rejects("INVALID_PORT", 3, "-telnet", "console.example", "65536");
            Rejects("INVALID_PORT", 3, "-telnet", "console.example", "");
            Rejects("INVALID_PORT", 3, "-telnet", "console.example", "23x");
            Rejects("INVALID_PORT", 3, "-telnet", "-P", "0", "console.example");
            Rejects("INVALID_PORT", 3, "-telnet", "-P", "-1", "console.example");
            Rejects("INVALID_PORT", 1, "telnet://console.example:0/");
            Rejects("INVALID_PORT", 1, "telnet://console.example:65536");
            Rejects("INVALID_PORT", 1, "telnet://console.example:/");
            Rejects("INVALID_PORT", 1, "telnet://console.example:-1/");
            Rejects("INVALID_PORT", 1, "telnet://[2001:db8::1]:/");
            Rejects("UNKNOWN_OPTION", 3, "-telnet", "console.example", "-1");
            Rejects("OPTION_VALUE", 2, "-telnet", "-P");
            Rejects("OPTION_VALUE", 3, "-telnet", "console.example", "-l");
            Rejects("OPTION_VALUE", 2, "-telnet", "-l", "-P", "console.example");

            Rejects("DUPLICATE_OPTION", 4, "-telnet", "console.example", "23", "2323");
            Rejects("DUPLICATE_OPTION", 4, "-telnet", "console.example", "23", "-P", "2323");
            Rejects("DUPLICATE_OPTION", 5, "-telnet", "console.example", "-P", "23", "2323");
            Rejects("DUPLICATE_OPTION", 4, "-telnet", "-P", "23", "-P", "2323", "console.example");
            Rejects("DUPLICATE_OPTION", 2, "telnet://console.example:23/", "-P", "2323");
            Rejects("DUPLICATE_OPTION", 3, "-P", "2323", "telnet://console.example:23/");
            Rejects("DUPLICATE_OPTION", 2, "-telnet", "-telnet", "console.example");
            Rejects("DUPLICATE_OPTION", 4, "-telnet", "-l", "demo", "-l", "demo", "console.example");
            Rejects("DUPLICATE_USER", 4, "-telnet", "-l", "demo", "demo@console.example");
            Rejects("EXTRA_ARGUMENT", 4, "-telnet", "console.example", "23", "other");
            Rejects("EXTRA_ARGUMENT", 2, "telnet://console.example/", "2323");
            Rejects("EXTRA_ARGUMENT", 2, "telnet://console.example/", "telnet://console.example/");
            Rejects("MISSING_HOST", 0, "-telnet");
            Rejects("MISSING_HOST", 0, "-telnet", "-P", "2323");

            // A URI carries the endpoint and nothing else.
            foreach (var uri in new[]
            {
                "telnet://demo@console.example/", "telnet://demo:sentinel@console.example/",
                "telnet://console.example/path", "telnet://console.example//", "telnet://console.example/?sentinel",
                "telnet://console.example?sentinel", "telnet://console.example/#sentinel",
                "telnet://console.example#sentinel", "telnet://console.example\\sentinel",
                "telnet://console.example:23:23", "telnet://2001:db8::1/", "telnet://[2001:db8::1/",
                "telnet://[2001:db8::1]23", "telnet://[2001:db8::1]x:23", "telnet://console.example\u0007/",
                "telnet://console.example /", "telnet://console%2Eexample/",
            })
                Rejects("TELNET_URI", 1, uri);
            foreach (var host in new[]
            {
                "telnet://", "telnet:///", "telnet://:23", "telnet://[]", "telnet://[console.example]",
                "telnet://[2001:db8::zz]/", "telnet://192.0.2.010/", "telnet://-console.example/",
            })
                Rejects("INVALID_HOST", 1, host);
            Rejects("INVALID_HOST", 2, "-telnet", "console.example:2323");
            Rejects("INVALID_HOST", 2, "-telnet", "[2001:db8::zz]");
            Rejects("INVALID_HOST", 2, "-telnet", "console\u0007.example");
            Rejects("INVALID_HOST", 2, "-telnet", "console.example/path");
            Rejects("INVALID_HOST", 2, "-telnet", "", "23");
            Rejects("INVALID_LOGIN", 0, "-telnet", "demo:sentinel@console.example");
            Rejects("INVALID_HOST", 2, "-telnet", "a@b@console.example");

            // No secret, no saved session and no option that belongs to another
            // protocol is carried into a Telnet request.
            Rejects("PASSWORD_OPTION", 3, "-telnet", "console.example", "-pw", "sentinel");
            Rejects("PASSWORD_OPTION", 2, "-telnet", "-pwfile", "sentinel", "console.example");
            Rejects("PASSWORD_OPTION", 2, "telnet://console.example/", "--password", "sentinel");
            Rejects("TELNET_PROFILE", 2, "-telnet", "-load", "sentinel");
            Rejects("TELNET_PROFILE", 1, "-load", "sentinel", "-telnet");
            Rejects("TELNET_PROFILE", 1, "-load", "sentinel", "telnet://console.example/");
            Rejects("TELNET_PROFILE", 2, "telnet://console.example/", "-load", "sentinel");
            Rejects("TELNET_PROFILE", 1, "@sentinel", "-telnet");
            Rejects("TELNET_PROFILE", 1, "@sentinel", "-P", "2323", "telnet://console.example/");
            foreach (var option in new[] { "-ssh", "-i", "-m", "-agent", "-noagent", "-hostkey", "-L", "-R", "-D",
                "-t", "-T", "-2", "-C", "-raw", "-rlogin", "-serial", "-p", "-N", "-v" })
            {
                Rejects("UNKNOWN_OPTION", 2, "-telnet", option, "console.example");
                Rejects("UNKNOWN_OPTION", 2, "telnet://console.example/", option);
            }
        }

        // Ordinary launch: Telnet only when named.
        Shared();
        foreach (var ssh in new[] { new[] { "console.example", "23" }, ["console.example", "-P", "23"],
            ["-ssh", "console.example", "23"] })
            assert(Launch(ssh) is { Action: SuttyLaunchAction.OpenSsh, Telnet: null, Target.Port: 23 },
                "port 23 alone keeps the SSH reading");
        assert(SuttyLaunchRequestParser.Parse("-telnet \"console.example\" 2323").Telnet ==
            new TelnetLaunchTarget("console.example", 2323, ""), "single string launch");
        // Text consumed by another option is that option's value, never the protocol.
        foreach (var name in new[] { "telnet://console.example", "TELNET://console.example:2323/", "-telnet" })
        {
            if (name != "-telnet")
            {
                assert(Launch("-load", name) is
                    { Action: SuttyLaunchAction.LoadSshProfile, SavedHostReference: var loaded, Telnet: null } &&
                    loaded == name, "a saved session may be named like a Telnet address");
                assert(Launch("-load", name, "-P", "2222") is
                    { Action: SuttyLaunchAction.LoadSshProfile, Overrides.Port: 2222, Telnet: null },
                    "a saved session named like a Telnet address keeps its overrides");
                assert(Launch("@" + name).Action == SuttyLaunchAction.LoadSshProfile,
                    "a leading session name may look like a Telnet address");
            }
            assert(Launch("@Lab", name) is
                { Action: SuttyLaunchAction.LoadSshProfile, SavedHostReference: var joined, Telnet: null } &&
                joined == "Lab " + name || name == "-telnet", "a leading session name runs to its last word");
        }
        foreach (var value in new[] { "telnet://console.example/", "-telnet" })
        {
            assert(Launch("console.example", "-l", value) is { Telnet: null } &&
                Launch("console.example", "-P", value) is { Action: SuttyLaunchAction.Invalid, Telnet: null } &&
                Launch("console.example", "-i", value) is { Telnet: null } &&
                Launch("console.example", "-L", value) is { Action: SuttyLaunchAction.Invalid, ErrorCode: "FORWARD" },
                "an SSH option value never selects Telnet");
        }
        assert(Launch("-load", "demo", "-telnet") is { ErrorCode: "TELNET_PROFILE", ArgumentNumber: 1 } &&
            Launch("-load", "telnet://console.example", "-telnet") is { ErrorCode: "TELNET_PROFILE", ArgumentNumber: 1 } &&
            Launch("-load", "telnet://console.example", "telnet://console.example") is
                { ErrorCode: "TELNET_PROFILE", ArgumentNumber: 1 },
            "a saved session and Telnet together are rejected");
        assert(Launch("--host", "telnet://console.example/") is
            { Action: SuttyLaunchAction.OpenSavedHost, Telnet: null }, "--host stays a saved host reference");

        // Telnet role: the protocol is implied, the grammar is the same.
        File.WriteAllText(exe + ".role", "telnet");
        Shared();
        Opens("console.example", 23, "", ["console.example"]);
        Opens("console.example", 2323, "", ["console.example", "2323"], ["-P", "2323", "console.example"]);
        Opens("2001:db8::1", 2323, "demo", ["demo@[2001:db8::1]", "2323"]);
        Rejects("MISSING_HOST", 0);
        Rejects("UNKNOWN_OPTION", 1, "-ssh", "console.example");
        Rejects("INVALID_HOST", 1, "sftp://console.example/");
        Rejects("INVALID_HOST", 1, "ssh://console.example/");
        Rejects("TELNET_PROFILE", 1, "-load", "sentinel");
        Rejects("TELNET_PROFILE", 1, "@sentinel");

        // The existing roles keep their scope.
        File.WriteAllText(exe + ".role", "ssh");
        Rejects("UNKNOWN_OPTION", 1, "-telnet", "console.example");
        Rejects("INVALID_HOST", 0, "telnet://console.example/");
        File.WriteAllText(exe + ".role", "sftp");
        Rejects("SFTP_FORMAT", 0, "-telnet", "console.example");
        Rejects("SFTP_FORMAT", 0, "telnet://console.example/");
        File.Delete(exe + ".role");
    }
}
