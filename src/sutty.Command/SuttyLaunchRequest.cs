using sutty.Core.Models;
using System.Net;

namespace sutty.Command;

public enum SuttyLaunchAction
{
    Default,
    OpenSavedHost,
    OpenSsh,
    LoadSshProfile,
    OpenTelnet,
    ShowHelp,
    ShowVersion,
    Invalid,
}

/// <summary>A credential-free request parsed from Sutty's process arguments.</summary>
public sealed record SuttyLaunchRequest(
    SuttyLaunchAction Action,
    string SavedHostReference = "",
    string ErrorCode = "",
    SshLaunchTarget? Target = null,
    SshProfileOverrides? Overrides = null,
    SessionMode Mode = SessionMode.Integrated,
    string InitialRemotePath = "/")
{
    public int ArgumentNumber { get; init; }
    public TelnetLaunchTarget? Telnet { get; init; }
    public static SuttyLaunchRequest Default { get; } = new(SuttyLaunchAction.Default);
}

public sealed record SshProfileOverrides(string? Username, int? Port, string? KeyPath,
    bool? UseAgent, string? RequiredHostKey);

/// <summary>
/// One plaintext endpoint. The username is only a hint for display: it is never
/// sent, typed or stored on the caller's behalf.
/// </summary>
public sealed record TelnetLaunchTarget(string Host, int Port, string UsernameHint);

public sealed record SshLaunchTarget(string Host, string Username, int Port,
    SshAuthMethod AuthMethod, string KeyPath, string CommandFile, string? RequiredHostKey, IReadOnlyList<SshPortForwardingRule> Forwardings);

public static partial class SuttyLaunchRequestParser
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
        if (tokens.Count == 2 && string.Equals(tokens[0], "--host", StringComparison.OrdinalIgnoreCase))
        {
            reference = tokens[1];
        }
        else if (tokens.Count == 1 && tokens[0].StartsWith("--host=", StringComparison.OrdinalIgnoreCase))
        {
            reference = tokens[0]["--host=".Length..];
        }
        // An SFTP address needs no renamed executable and no .role file. Only the first
        // argument selects it, so an option value such as -load "sftp://x" stays a
        // name. ParseSftp rejects anything else on the line: it is never retried as SSH.
        else if (tokens[0].StartsWith("sftp://", StringComparison.OrdinalIgnoreCase))
            return ParseSftp(tokens);
        else return NamesTelnet(tokens) ? ParseTelnet(tokens) : ParseSsh(tokens);

        reference = reference.Trim();
        if (reference.Length is < 1 or > 128 || reference.Any(char.IsControl))
            return new SuttyLaunchRequest(SuttyLaunchAction.Invalid, ErrorCode: "INVALID_HOST_REFERENCE");
        return new SuttyLaunchRequest(SuttyLaunchAction.OpenSavedHost, reference);
    }

    private static SuttyLaunchRequest Invalid(string code = "UNSUPPORTED_ARGUMENTS", int number = 0) =>
        new(SuttyLaunchAction.Invalid, ErrorCode: code) { ArgumentNumber = number };

    private static SuttyLaunchRequest ParseSsh(IReadOnlyList<string> tokens)
    {
        string? host = null, user = null, profile = null;
        var port = 22;
        var auth = SshAuthMethod.Password;
        var key = "";
        var commandFile = "";
        string? pin = null;
        var forwards = new List<SshPortForwardingRule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // PuTTY reads everything after a leading '@' as one session name, so callers
        // and shortcuts write `putty.exe @My Session` without quotes. Rejoin only
        // when no option follows, which keeps `@name -P 2222` an override.
        var leadingSession = tokens.Count > 1 && tokens[0].StartsWith('@');
        if (leadingSession && !tokens.Skip(1).Any(t => t.StartsWith('-')))
            tokens = [string.Join(' ', tokens)];
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "-load" || token.StartsWith('@'))
            {
                if (profile != null || (token == "-load" && ++i == tokens.Count)) return Invalid("PROFILE");
                profile = token == "-load" ? tokens[i] : token[1..];
                if (profile.Length is < 1 or > 128 || profile.StartsWith('-') ||
                    profile != profile.Trim() || profile.Any(char.IsControl)) return Invalid("PROFILE");
                continue;
            }
            if (!token.StartsWith('-'))
            {
                if (host == null)
                {
                    host = token;
                    continue;
                }
                // PuTTY's documented form is `putty [-ssh] [user@]host [port]`.
                // A second positional is the port, and only when -P is absent.
                if (seen.Contains("-P"))
                    return Invalid(TryPort(token, out _) ? "DUPLICATE_OPTION" : "EXTRA_ARGUMENT", i + 1);
                if (!TryPort(token, out port)) return Invalid("INVALID_PORT", i + 1);
                seen.Add("-P");
                continue;
            }
            if (token is "-L" or "-R" or "-D")
            {
                if (++i == tokens.Count || forwards.Count >= 16 ||
                    ParseForward(token, tokens[i]) is not { } rule ||
                    forwards.Any(f => f.BindPort == rule.BindPort &&
                        (f.Type == SshPortForwardingType.Remote) == (rule.Type == SshPortForwardingType.Remote)))
                    return Invalid("FORWARD");
                forwards.Add(rule);
                continue;
            }
            if (!seen.Add(token)) return Invalid("DUPLICATE_OPTION", i + 1);
            if (token is "-ssh" or "-t" or "-T" or "-noagent") continue;
            // Requests for what Sutty already does: SSH-2 only, no agent or X11
            // forwarding. -C asks for compression, which never changes the endpoint.
            // After a leading '@' PuTTY would look up `name -2` as a whole. Dropping
            // the option here could select a different saved session, so reject it.
            // `-load "name" -2` states the same request without ambiguity.
            if (token is "-2" or "-a" or "-x" or "-C")
            {
                if (leadingSession) return Invalid("PROFILE", i + 1);
                continue;
            }
            if (token == "-agent") { auth = SshAuthMethod.Agent; continue; }
            if (token is not ("-P" or "-l" or "-i" or "-m" or "-hostkey"))
                return Invalid(token is "-pw" or "-pwfile" or "--password" ? "PASSWORD_OPTION" : "UNKNOWN_OPTION", i + 1);
            if (++i == tokens.Count) return Invalid("OPTION_VALUE", i);
            var value = tokens[i];
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-') || value.Any(char.IsControl))
                return Invalid("OPTION_VALUE", i);
            switch (token)
            {
                case "-P":
                    if (!TryPort(value, out port)) return Invalid("INVALID_PORT", i + 1);
                    break;
                case "-l": user = value; break;
                case "-hostkey":
                    if (value.Length != 50 || !value.StartsWith("SHA256:", StringComparison.Ordinal) ||
                        !Convert.TryFromBase64String(value[7..] + "=", new byte[32], out var size) || size != 32)
                        return Invalid("HOSTKEY", i + 1);
                    pin = value;
                    break;
                case "-m":
                    if (!TryLocalPath(value, out commandFile)) return Invalid("COMMAND_PATH", i + 1);
                    break;
                case "-i":
                    if (!TryLocalPath(value, out key)) return Invalid("KEY_PATH", i + 1);
                    auth = SshAuthMethod.PublicKey;
                    break;
            }
        }
        if (seen.Contains("-T") && commandFile.Length == 0 ||
            commandFile.Length != 0 && (seen.Contains("-t") || forwards.Count != 0)) return Invalid("COMMAND_MODE");
        if (seen.Contains("-agent") && (seen.Contains("-noagent") || key.Length != 0)) return Invalid("AUTH_CONFLICT");
        if (profile != null)
        {
            if (host != null || commandFile.Length != 0 || forwards.Count != 0 || !ValidLogin(user)) return Invalid("PROFILE_CONFLICT");
            bool? agent = seen.Contains("-agent") ? true : seen.Contains("-noagent") ? false : null;
            SshProfileOverrides? changes = null;
            if (user != null || seen.Contains("-P") || key.Length != 0 || agent != null || pin != null)
                changes = new(user, seen.Contains("-P") ? port : null, seen.Contains("-i") ? key : null, agent, pin);
            return new(SuttyLaunchAction.LoadSshProfile, profile, Overrides: changes);
        }
        if (host == null) return Invalid("MISSING_HOST");
        int at = host.IndexOf('@');
        if (at >= 0)
        {
            if (user != null) return Invalid("DUPLICATE_USER");
            user = host[..at];
            host = host[(at + 1)..];
        }
        if (!ValidLogin(user)) return Invalid("INVALID_LOGIN");
        if (!TryHost(ref host)) return Invalid("INVALID_HOST");
        return new(SuttyLaunchAction.OpenSsh, Target: new(host, user ?? "", port, auth, key, commandFile, pin, forwards));
    }

    private static bool TryHost(ref string host)
    {
        if (host.StartsWith('[') && host.EndsWith(']') && host.Contains(':')) host = host[1..^1];
        return !(host.Length is 0 or > 253 || host.StartsWith('-') ||
            host.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '[' or ']' or '%' or '/' or '@') ||
            Uri.CheckHostName(host) == UriHostNameType.Unknown ||
            (IPAddress.TryParse(host, out var ip) && !host.Contains(':') && host != ip.ToString()));
    }

    private static bool TryPort(string value, out int port)
    {
        var valid = ushort.TryParse(value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var number) && number != 0;
        port = valid ? number : 22;
        return valid;
    }

    private static bool ValidLogin(string? user) =>
        user is null || user.Length is > 0 and <= 128 &&
        !user.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '@' or ':' or '/');

    internal static bool TryLocalPath(string value, out string fullPath)
    {
        fullPath = "";
        if (value.Contains('"') || value.Contains('\0') || value.StartsWith(@"\\") ||
            value.StartsWith("//") || (Path.IsPathRooted(value) && !Path.IsPathFullyQualified(value)) ||
            value.AsSpan(OperatingSystem.IsWindows() && Path.IsPathFullyQualified(value) ? 2 : 0).Contains(':'))
            return false;
        try
        {
            fullPath = Path.GetFullPath(value);
            return !fullPath.StartsWith(@"\\") && !fullPath.StartsWith("//");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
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
