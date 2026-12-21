using sutty.Core.Models;

namespace sutty.Command;

public static partial class SuttyLaunchRequestParser
{
    // Use the actual apphost path, never argv[0], the working directory or a name heuristic.
    public static SuttyLaunchRequest ParseForExecutable(string? executable, IReadOnlyList<string> args)
    {
        if (string.IsNullOrEmpty(executable)) return Invalid("INVALID_ROLE");
        try
        {
            using var file = File.OpenRead(executable + ".role");
            if (file.Length > 32) return Invalid("INVALID_ROLE");
            using var reader = new StreamReader(file);
            return reader.ReadToEnd().Trim() switch
            {
                "ssh" => ParseTerminal(args),
                "sftp" => ParseSftp(args),
                "telnet" => ParseTelnet(args),
                _ => Invalid("INVALID_ROLE"),
            };
        }
        catch (FileNotFoundException) { return ParseArguments(args); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Invalid("INVALID_ROLE"); }
    }

    private static SuttyLaunchRequest ParseTerminal(IReadOnlyList<string> args)
    {
        var request = ParseSsh(args);
        if (request.Action == SuttyLaunchAction.Invalid) return request;
        return request.Target is { CommandFile.Length: 0, Forwardings.Count: 0 }
            ? request with { Mode = SessionMode.TerminalOnly }
            : Invalid("TERMINAL_ONLY");
    }

    private static SuttyLaunchRequest ParseSftp(IReadOnlyList<string> args)
    {
        const string prefix = "sftp://";
        if (args.Count != 1 || !args[0].StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            args[0].Any(char.IsControl) || args[0].IndexOfAny(['?', '#', '\\']) >= 0)
            return Invalid("SFTP_FORMAT");

        // Split before decoding. Never let URI canonicalization discard credentials,
        // normalize traversal segments or reinterpret an ambiguous numeric address.
        var parts = args[0][prefix.Length..].Split('/', 2);
        var login = parts[0].Split('@');
        if (login.Length > 2 || (login.Length == 2 &&
            (!ValidLogin(login[0]) || login[0].Contains('%')))) return Invalid("SFTP_LOGIN");
        var endpoint = login[^1];
        var colon = endpoint.LastIndexOf(':');
        var port = "22";
        if (colon > endpoint.LastIndexOf(']'))
        {
            port = endpoint[(colon + 1)..];
            endpoint = endpoint[..colon];
        }
        if (endpoint.Contains(':') && !(endpoint.StartsWith('[') && endpoint.EndsWith(']')))
            return Invalid("INVALID_HOST");
        var request = ParseSsh(["-P", port, login.Length == 2 ? login[0] + "@" + endpoint : endpoint]);
        if (request.Target is null) return Invalid(request.ErrorCode == "INVALID_PORT" || port.StartsWith('-') || port.Length == 0
            ? "INVALID_PORT" : "INVALID_HOST");

        var path = parts.Length == 2 ? "/" + parts[1] : "/";
        for (int i = 0; i < path.Length; ++i)
        {
            if (path[i] != '%') continue;
            if (i + 2 >= path.Length || !Uri.IsHexDigit(path[i + 1]) || !Uri.IsHexDigit(path[i + 2]))
                return Invalid("SFTP_PATH");
            i += 2;
        }
        path = System.Net.WebUtility.UrlDecode(path.Replace("+", "%2B", StringComparison.Ordinal));
        if (path.Contains('\uFFFD') || path.Any(char.IsControl) ||
            path.Split('/').Any(part => part is "." or "..")) return Invalid("SFTP_PATH");
        return request with { Mode = SessionMode.SftpOnly, InitialRemotePath = path };
    }
}
