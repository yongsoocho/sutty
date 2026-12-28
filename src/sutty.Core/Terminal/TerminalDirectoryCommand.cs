namespace sutty.Core.Terminal;

/// <summary>Prepares POSIX shell input only. Never executes, reads terminal output, or probes a shell.</summary>
public static class TerminalDirectoryCommand
{
    public static string Prepare(string absoluteRemotePath)
    {
        ValidateAbsolutePath(absoluteRemotePath);
        // A leading slash cannot be a cd option. Single quotes protect spaces, shell
        // substitutions, semicolons, glob characters and Unicode names without changing them.
        return "cd '" + absoluteRemotePath.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
    }

    /// <summary>
    /// Reads a command that only changes the folder, so the Commands panel can follow it. The
    /// argument is ready for the shell. A longer command such as "cd /srv && git pull" is not
    /// one of these and runs as it is.
    /// </summary>
    public static bool TryReadChange(string command, out string argument)
    {
        var text = command.Trim();
        argument = "~";
        if (text == "cd") return true;
        if (!text.StartsWith("cd ", StringComparison.Ordinal)) return false;
        text = text[3..].Trim();
        if (text.StartsWith('-') || text.IndexOfAny(['\n', '\r', ';', '&', '|', '<', '>', '`', '(']) >= 0) return false;
        // Quotes, escapes, ~ and variables are the user's own shell syntax. Plain text may hold spaces.
        argument = text.IndexOfAny(['\'', '"', '\\', '$', '~', '*', '?', '[']) >= 0 ? text : $"'{text}'";
        return true;
    }

    /// <summary>True when the folder does not depend on the current one, which may be gone.</summary>
    public static bool IsAbsoluteArgument(string argument) =>
        argument.TrimStart('\'', '"') is ['/', ..] or ['~', ..] or ['$', 'H', 'O', 'M', 'E', ..];

    public static void ValidateAbsolutePath(string absoluteRemotePath)
    {
        if (string.IsNullOrEmpty(absoluteRemotePath) || absoluteRemotePath[0] != '/' ||
            absoluteRemotePath.Length > 32_768 || absoluteRemotePath.Any(char.IsControl) ||
            absoluteRemotePath.Contains('\u2028') || absoluteRemotePath.Contains('\u2029'))
            throw new ArgumentException("Enter an absolute remote path without control characters.",
                nameof(absoluteRemotePath));
    }
}
