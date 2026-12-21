using sutty.Core.Models;

namespace sutty.Command;

public static partial class SuttyLaunchRequestParser
{
    private const string TelnetScheme = "telnet://";

    // Telnet is opened only when the caller names it. A port number, including 23,
    // never selects the protocol. Neither does text that another option consumes:
    // a saved session may be named `telnet://console.example`, and a leading '@'
    // without options is one session name to its last word.
    private static bool NamesTelnet(IReadOnlyList<string> tokens)
    {
        if (tokens[0].StartsWith('@') && !tokens.Skip(1).Any(t => t.StartsWith('-'))) return false;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token is "-load" or "-P" or "-l" or "-i" or "-m" or "-hostkey" or "-L" or "-R" or "-D") i++;
            else if (token == "-telnet" || token.StartsWith(TelnetScheme, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// <c>[-telnet] [user@]host [port]</c>, <c>-P port</c>, <c>-l user</c> and
    /// <c>telnet://host[:port][/]</c>. The protocol is already decided here, so every
    /// other option is rejected instead of being read with its SSH meaning.
    /// </summary>
    private static SuttyLaunchRequest ParseTelnet(IReadOnlyList<string> tokens)
    {
        string? host = null, user = null;
        var port = 23;
        var hostNumber = 0;
        bool uri = false, portSet = false, userSet = false, protocolSet = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "-load" || token.StartsWith('@')) return Invalid("TELNET_PROFILE", i + 1);
            if (!token.StartsWith('-'))
            {
                if (host == null)
                {
                    host = token;
                    hostNumber = i + 1;
                    if (!token.StartsWith(TelnetScheme, StringComparison.OrdinalIgnoreCase)) continue;
                    uri = true;
                    if (!TrySplitTelnetUri(token, out host, out var uriPort)) return Invalid("TELNET_URI", i + 1);
                    if (uriPort == null) continue;
                    if (portSet) return Invalid("DUPLICATE_OPTION", i + 1);
                    if (!TryPort(uriPort, out port)) return Invalid("INVALID_PORT", i + 1);
                    portSet = true;
                    continue;
                }
                // Same rule as SSH: a second positional is the port, once, and a URI
                // is always complete on its own.
                if (uri) return Invalid("EXTRA_ARGUMENT", i + 1);
                if (portSet) return Invalid(TryPort(token, out _) ? "DUPLICATE_OPTION" : "EXTRA_ARGUMENT", i + 1);
                if (!TryPort(token, out port)) return Invalid("INVALID_PORT", i + 1);
                portSet = true;
                continue;
            }
            if (token == "-telnet")
            {
                if (protocolSet) return Invalid("DUPLICATE_OPTION", i + 1);
                protocolSet = true;
                continue;
            }
            if (token is not ("-P" or "-l"))
                return Invalid(token is "-pw" or "-pwfile" or "--password" ? "PASSWORD_OPTION" : "UNKNOWN_OPTION", i + 1);
            if (token == "-P" ? portSet : userSet) return Invalid("DUPLICATE_OPTION", i + 1);
            if (++i == tokens.Count) return Invalid("OPTION_VALUE", i);
            var value = tokens[i];
            if (token == "-P")
            {
                if (!TryPort(value, out port)) return Invalid("INVALID_PORT", i + 1);
                portSet = true;
                continue;
            }
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-') || value.Any(char.IsControl))
                return Invalid("OPTION_VALUE", i);
            user = value;
            userSet = true;
        }
        if (host == null) return Invalid("MISSING_HOST");
        int at = uri ? -1 : host.IndexOf('@');
        if (at >= 0)
        {
            if (user != null) return Invalid("DUPLICATE_USER", hostNumber);
            user = host[..at];
            host = host[(at + 1)..];
        }
        if (!ValidLogin(user)) return Invalid("INVALID_LOGIN");
        if (!TryHost(ref host)) return Invalid("INVALID_HOST", hostNumber);
        return new(SuttyLaunchAction.OpenTelnet, Mode: SessionMode.TerminalOnly)
        {
            Telnet = new(host, port, user ?? ""),
        };
    }

    // Split by hand. Uri would decode, lower-case and silently drop parts that
    // must be rejected: credentials, a path, a query or a fragment.
    private static bool TrySplitTelnetUri(string value, out string host, out string? port)
    {
        port = null;
        host = value[TelnetScheme.Length..];
        if (host.EndsWith('/')) host = host[..^1];
        if (host.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '/' or '\\' or '?' or '#' or '@' or '%'))
            return false;
        var colon = host.LastIndexOf(':');
        if (host.StartsWith('['))
        {
            var close = host.IndexOf(']');
            if (close < 0 || (close != host.Length - 1 && close != colon - 1)) return false;
            if (close == host.Length - 1) return true;
        }
        else if (colon < 0) return true;
        else if (colon != host.IndexOf(':')) return false;
        port = host[(colon + 1)..];
        host = host[..colon];
        return true;
    }
}
