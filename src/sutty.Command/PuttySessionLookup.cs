using Microsoft.Win32;
using System.Globalization;
using System.Net;
using System.Text;

namespace sutty.Command;

/// <summary>
/// Resolves a single, transient SSH session. Unlike the interactive importer,
/// a launch cannot skip malformed fields, guess ports or downgrade a route.
/// </summary>
public static class PuttySessionLookup
{
    public static HostProfile? Find(string name, SshProfileOverrides? changes)
    {
        return OperatingSystem.IsWindows() ? FindWindows(name, changes) : null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static HostProfile? FindWindows(string name, SshProfileOverrides? changes)
    {
        try
        {
            using var sessions = Registry.CurrentUser.OpenSubKey(@"Software\SimonTatham\PuTTY\Sessions", writable: false);
            if (sessions == null) return null;
            var key = Match(name, sessions.GetSubKeyNames());
            if (key == null) return null;
            // Open only an enumerated child. Never interpret user text as a registry path.
            using var session = sessions.OpenSubKey(key, writable: false) ?? throw Invalid();
            var fields = session.GetValueNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Read(name, field =>
            {
                if (!fields.Contains(field)) return null;
                if (session.GetValueKind(field) is not (RegistryValueKind.String or RegistryValueKind.DWord))
                    throw Invalid();
                return session.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames) ?? throw Invalid();
            }, changes);
        }
        catch (System.Security.SecurityException) { throw Invalid(); }
    }

    private static InvalidDataException Invalid() => new("Ambiguous or unsupported saved SSH session.");

    internal static string? Match(string name, IEnumerable<string> keys)
    {
        if (name.Length is < 1 or > 128 || name != name.Trim() || name.Any(char.IsControl)) throw Invalid();
        string? match = null;
        foreach (var key in keys)
        {
            if (!name.Equals(DecodeName(key), StringComparison.OrdinalIgnoreCase)) continue;
            if (match != null) throw Invalid();
            match = key;
        }
        return match;
    }

    // PuTTY escapes bytes as %HH, including literal percent signs. Decode once.
    internal static string? DecodeName(string key)
    {
        if (!key.Contains('%')) return key;
        var bytes = new byte[key.Length];
        int length = 0;
        for (int i = 0; i < key.Length; i++)
        {
            if (key[i] == '%')
            {
                if (i + 2 >= key.Length || !byte.TryParse(key.AsSpan(i + 1, 2),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[length++])) return null;
                i += 2;
            }
            else if (key[i] <= 127) bytes[length++] = (byte)key[i];
            else return null;
        }
        try { return new UTF8Encoding(false, true).GetString(bytes, 0, length); }
        catch (DecoderFallbackException)
        {
            // Legacy Windows session names used the active ANSI code page.
            var ansi = CodePagesEncodingProvider.Instance.GetEncoding(0);
            if (ansi == null) return null;
            var decoded = ansi.GetString(bytes, 0, length);
            return bytes.AsSpan(0, length).SequenceEqual(ansi.GetBytes(decoded)) ? decoded : null;
        }
    }

    internal static HostProfile Read(string name, Func<string, object?> read, SshProfileOverrides? changes = null)
    {
        // Request only known fields. Never fetch passwords, passphrases or proxy command templates.
        string Text(string field) => read(field) switch
        {
            null => "",
            string value when value.Length <= 4096 && !value.Any(char.IsControl) => value,
            _ => throw Invalid(),
        };
        int Number(string field, int missing = 0) => read(field) switch
        {
            int value => value,
            null => missing,
            _ => throw Invalid(),
        };
        int Port(string field) => Number(field) is > 0 and <= 65535 and var port ? port : throw Invalid();

        if (!Text("Protocol").Equals("ssh", StringComparison.OrdinalIgnoreCase) ||
            Number("NoPTY") != 0 || Number("SshNoShell") != 0 || Number("AgentFwd") != 0 ||
            Number("X11Forward") != 0 || Text("AuthPlugin") != "" || Text("DetachedCertificate") != "" ||
            Text("RemoteCommand") != "" || Text("SSHManualHostKeys") != "" || Text("LogHost") != "" ||
            Number("LocalPortAcceptAll") != 0 || Number("RemotePortAcceptAll") != 0)
            throw Invalid();

        var user = Text("UserName");
        if (user.Length > 128 || user.Any(c => char.IsWhiteSpace(c) || c is ':' or '@' or '/') ||
            (user.Length == 0 && Number("UserNameFromEnvironment") != 0)) throw Invalid();

        var key = Text("PublicKeyFile");
        if (key.Length > 0 && (!Path.IsPathFullyQualified(key) ||
            !SuttyLaunchRequestParser.TryLocalPath(key, out key))) throw Invalid();
        var agent = Number("TryAgent", 1);
        if (agent is not (0 or 1)) throw Invalid();

        var host = Host(Text("HostName"));
        var port = Port("PortNumber");
        if (changes != null)
        {
            user = changes.Username ?? user;
            port = changes.Port ?? port;
            key = changes.KeyPath ?? key;
            if (changes.UseAgent == true) key = "";
        }

        // Require an explicit method. An unrecognised legacy proxy must never become Direct.
        var method = Number("ProxyMethod", -1);
        var route = new HostRouteProfile();
        if (method != 0)
        {
            var proxyLocalhost = Number("ProxyLocalhost");
            var proxyDns = Number("ProxyDNS", 1);
            if (method is not (1 or 2 or 3) || Text("ProxyUsername") != "" ||
                Text("ProxyExcludeList") != "" || proxyDns is not (1 or 2) ||
                proxyLocalhost is not (0 or 1)) throw Invalid();

            // PuTTY bypasses the proxy for loopback unless explicitly enabled.
            // Never turn a bypass into a proxy connection or silently go Direct.
            IPAddress.TryParse(host, out var address);
            if (proxyLocalhost == 0 && (host.TrimEnd('.').Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                address != null && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address)))
                throw Invalid();

            // SSH.NET's SOCKS4 connector resolves locally and speaks IPv4, not
            // SOCKS4a. Restrict Auto to literal IPv4 so DNS cannot change the route.
            if (method == 1 && (proxyDns != 1 ||
                address?.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)) throw Invalid();
            route = new()
            {
                Id = "putty-proxy", DisableDirect = true, ProxyDns = method != 1,
                Type = method switch { 1 => "Socks4", 2 => "Socks5", _ => "HttpConnect" },
                Host = Host(Text("ProxyHost")), Port = Port("ProxyPort"),
            };
        }

        return new HostProfile
        {
            DisplayName = name, Host = host, Port = port, Username = user,
            PrivateKeyPath = key,
            AuthMethod = key.Length > 0 ? "PublicKey" : changes?.UseAgent == true ? "Agent" : "Password",
            TryAgentBeforePassword = key.Length == 0 && changes?.UseAgent == null && agent == 1,
            Route = route, Tunnels = Forwardings(Text("PortForwardings")),
        };
    }

    private static string Host(string value)
    {
        if (value.StartsWith('[') && value.EndsWith(']') && value.Contains(':')) value = value[1..^1];
        if (value.Length is < 1 or > 253 || value.StartsWith('-') ||
            value.Any(c => char.IsWhiteSpace(c) || c is '[' or ']' or '%' or '/' or '@') ||
            Uri.CheckHostName(value) == UriHostNameType.Unknown ||
            (IPAddress.TryParse(value, out var ip) && !value.Contains(':') && value != ip.ToString()))
            throw Invalid();
        return value;
    }

    private static List<HostTunnelProfile> Forwardings(string value)
    {
        static int Port(string text) => ushort.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture,
            out var port) && port > 0 ? port : throw Invalid();

        var result = new List<HostTunnelProfile>();
        if (value.Length == 0) return result;
        foreach (var rule in value.Split(','))
        {
            var separator = rule.IndexOf('=');
            if (result.Count == 16 || separator < 2 || rule[0] is not ('L' or 'R' or 'D')) throw Invalid();
            var bind = rule[1..separator];
            if (bind.StartsWith("127.0.0.1:", StringComparison.Ordinal)) bind = bind["127.0.0.1:".Length..];
            var port = Port(bind);
            if (result.Any(t => t.BindPort == port && (t.Type == "Remote") == (rule[0] == 'R'))) throw Invalid();
            var target = rule[(separator + 1)..];
            if (rule[0] == 'D')
            {
                if (target.Length != 0) throw Invalid();
                result.Add(new() { Type = "Dynamic", BindPort = port });
                continue;
            }
            var colon = target.LastIndexOf(':');
            if (colon < 1) throw Invalid();
            result.Add(new()
            {
                Type = rule[0] == 'R' ? "Remote" : "Local", BindPort = port,
                DestinationHost = Host(target[..colon]), DestinationPort = Port(target[(colon + 1)..]),
            });
        }
        return result;
    }
}
