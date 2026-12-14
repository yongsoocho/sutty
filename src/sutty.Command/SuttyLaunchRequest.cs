using sutty.Core.Models;
using System.Net;

namespace sutty.Command;

public enum SuttyLaunchAction
{
    Default,
    OpenSavedHost,
    OpenSsh,
    LoadSshProfile,
    ShowHelp,
    ShowVersion,
    Invalid,
}

/// <summary>A credential-free request parsed from Sutty's process arguments.</summary>
public sealed record SuttyLaunchRequest(
    SuttyLaunchAction Action,
    string SavedHostReference = "",
    string ErrorCode = "",
    SshLaunchTarget? Target = null)
{
    public static SuttyLaunchRequest Default { get; } = new(SuttyLaunchAction.Default);
}

public sealed record SshLaunchTarget(string Host, string Username, int Port,
    SshAuthMethod AuthMethod, string KeyPath, string CommandFile, string? RequiredHostKey, IReadOnlyList<SshPortForwardingRule> Forwardings);

public static class SuttyLaunchRequestParser
{
    public static SuttyLaunchRequest Parse(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
            return SuttyLaunchRequest.Default;

        if (!TryTokenize(arguments, out var tokens) || tokens.Count == 0)
            return new SuttyLaunchRequest(SuttyLaunchAction.Invalid, ErrorCode: "INVALID_QUOTES");

        return ParseArguments(tokens);
    }

    // The apphost has already split the Windows command line, including escaped
    // quotes and trailing backslashes. Never join and re-tokenize that array.
    public static SuttyLaunchRequest ParseArguments(IReadOnlyList<string> tokens)
    {
        if (tokens.Count == 0) return SuttyLaunchRequest.Default;
        if (tokens.Count == 1 && tokens[0] is "--help" or "-h" or "/?")
            return new SuttyLaunchRequest(SuttyLaunchAction.ShowHelp);
        if (tokens.Count == 1 && tokens[0] is "--version" or "-V")
            return new SuttyLaunchRequest(SuttyLaunchAction.ShowVersion);

        string reference;
        var action = SuttyLaunchAction.OpenSavedHost;
        if (tokens.Count == 2 && string.Equals(tokens[0], "--host", StringComparison.OrdinalIgnoreCase))
        {
            reference = tokens[1];
        }
        else if (tokens.Count == 1 && tokens[0].StartsWith("--host=", StringComparison.OrdinalIgnoreCase))
        {
            reference = tokens[0]["--host=".Length..];
        }
        else if (tokens.Count == 2 && tokens[0] == "-load")
        {
            reference = tokens[1];
            action = SuttyLaunchAction.LoadSshProfile;
        }
        else if (tokens.Count == 1 && tokens[0].StartsWith('@'))
        {
            reference = tokens[0][1..];
            action = SuttyLaunchAction.LoadSshProfile;
        }
        else return ParseSsh(tokens);

        if (action == SuttyLaunchAction.LoadSshProfile &&
            (reference != reference.Trim() || reference.StartsWith('-'))) return Invalid();
        reference = reference.Trim();
        if (reference.Length is < 1 or > 128 || reference.Any(char.IsControl))
            return new SuttyLaunchRequest(SuttyLaunchAction.Invalid, ErrorCode: "INVALID_HOST_REFERENCE");
        return new SuttyLaunchRequest(action, reference);
    }

    private static SuttyLaunchRequest Invalid() =>
        new(SuttyLaunchAction.Invalid, ErrorCode: "UNSUPPORTED_ARGUMENTS");

    private static SuttyLaunchRequest ParseSsh(IReadOnlyList<string> tokens)
    {
        string? host = null, user = null;
        var port = 22;
        var auth = SshAuthMethod.Password;
        var key = "";
        var commandFile = "";
        string? pin = null;
        var forwards = new List<SshPortForwardingRule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!token.StartsWith('-'))
            {
                if (host != null) return Invalid();
                host = token;
                continue;
            }
            if (token is "-L" or "-R" or "-D")
            {
                if (++i == tokens.Count || forwards.Count >= 16 ||
                    ParseForward(token, tokens[i]) is not { } rule ||
                    forwards.Any(f => f.BindPort == rule.BindPort &&
                        (f.Type == SshPortForwardingType.Remote) == (rule.Type == SshPortForwardingType.Remote)))
                    return Invalid();
                forwards.Add(rule);
                continue;
            }
            if (!seen.Add(token)) return Invalid();
            if (token is "-ssh" or "-t" or "-T" or "-noagent") continue;
            if (token == "-agent") { auth = SshAuthMethod.Agent; continue; }
            if (token is not ("-P" or "-l" or "-i" or "-m" or "-hostkey") || ++i == tokens.Count) return Invalid();
            var value = tokens[i];
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-') || value.Any(char.IsControl))
                return Invalid();
            switch (token)
            {
                case "-P":
                    if (!ushort.TryParse(value, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var number) || number == 0)
                        return Invalid();
                    port = number;
                    break;
                case "-l": user = value; break;
                case "-hostkey":
                    if (value.Length != 50 || !value.StartsWith("SHA256:", StringComparison.Ordinal) ||
                        !Convert.TryFromBase64String(value[7..] + "=", new byte[32], out var size) || size != 32)
                        return Invalid();
                    pin = value;
                    break;
                case "-m":
                    if (!Path.IsPathFullyQualified(value) || value.StartsWith(@"\\") ||
                        value.Contains('"') || value.AsSpan(2).Contains(':')) return Invalid();
                    commandFile = value;
                    break;
                case "-i":
                    if (!Path.IsPathFullyQualified(value) || value.Contains('"')) return Invalid();
                    key = value;
                    auth = SshAuthMethod.PublicKey;
                    break;
            }
        }
        if (seen.Contains("-T") && commandFile.Length == 0 ||
            commandFile.Length != 0 && (seen.Contains("-t") || forwards.Count != 0)) return Invalid();
        if (host == null || (seen.Contains("-agent") && (seen.Contains("-noagent") || key.Length != 0)))
            return Invalid();
        int at = host.IndexOf('@');
        if (at >= 0)
        {
            if (user != null) return Invalid();
            user = host[..at];
            host = host[(at + 1)..];
        }
        if (user is { Length: 0 or > 128 } || user?.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '@' or ':' or '/') == true)
            return Invalid();
        if (host.StartsWith('[') && host.EndsWith(']') && host.Contains(':')) host = host[1..^1];
        if (host.Length is 0 or > 253 || host.StartsWith('-') ||
            host.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '[' or ']' or '%' or '/' or '@') ||
            Uri.CheckHostName(host) == UriHostNameType.Unknown ||
            (IPAddress.TryParse(host, out var ip) && !host.Contains(':') && host != ip.ToString()))
            return Invalid();
        return new(SuttyLaunchAction.OpenSsh, Target: new(host, user ?? "", port, auth, key, commandFile, pin, forwards));
    }

    // Only loopback listeners. Reject ambiguous bind addresses and destination syntax.
    private static SshPortForwardingRule? ParseForward(string option, string value)
    {
        static bool Port(string s, out ushort result) => ushort.TryParse(s,
            System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out result) && result != 0;

        var parts = value.Split(':');
        if (!Port(parts[0], out var bind)) return null;
        if (option == "-D")
            return parts.Length == 1
                ? new() { Type = SshPortForwardingType.Dynamic, BindPort = bind } : null;
        if (parts.Length != 3 || !Port(parts[2], out var destination) ||
            Uri.CheckHostName(parts[1]) is not (UriHostNameType.Dns or UriHostNameType.IPv4) ||
            parts[1].Any(char.IsControl))
            return null;
        return new()
        {
            Type = option == "-L" ? SshPortForwardingType.Local : SshPortForwardingType.Remote,
            BindPort = bind, DestinationHost = parts[1], DestinationPort = destination,
        };
    }

    private static bool TryTokenize(string arguments, out List<string> tokens)
    {
        tokens = [];
        var current = new System.Text.StringBuilder();
        var quoted = false;
        for (var index = 0; index < arguments.Length; index++)
        {
            var character = arguments[index];
            if (character == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(character) && !quoted)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }
            current.Append(character);
        }

        if (quoted)
            return false;
        if (current.Length > 0)
            tokens.Add(current.ToString());
        return true;
    }
}
