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
    /// True for one line that starts with cd. The shell alone decides what it means, so the
    /// command is not taken apart here.
    /// </summary>
    public static bool ChangesDirectory(string command)
    {
        var text = command.Trim();
        return (text == "cd" || text.StartsWith("cd ", StringComparison.Ordinal) || text.StartsWith("cd\t", StringComparison.Ordinal)) &&
               text.IndexOfAny(['\n', '\r']) < 0;
    }

    /// <summary>
    /// The same command for the shell, unchanged, which also prints the folder it ends in when it
    /// succeeds. <paramref name="currentDirectory"/> is a ready shell argument. It can be deleted
    /// meanwhile: a command that starts with an absolute folder still leaves it then.
    /// </summary>
    public static string Follow(string command, string currentDirectory, string marker)
    {
        var text = command.Trim();
        var leavesAnyway = text == "cd" || text[2..].TrimStart() is ['/' or '~', ..];
        return $"cd {currentDirectory} 2>/dev/null{(leavesAnyway ? "" : " || exit $?")}; " +
               $"trap '[ $? -eq 0 ] && printf \"\\n%s%s\" {marker} \"$PWD\"' EXIT; {command}";
    }

    /// <summary>Takes the folder that <see cref="Follow"/> printed off the output. Null when there is none.</summary>
    public static string? ReadFollowed(string marker, ref string output)
    {
        var start = output.LastIndexOf("\n" + marker, StringComparison.Ordinal);
        if (start < 0) return null;
        var directory = output[(start + 1 + marker.Length)..];
        output = output[..start];
        try { ValidateAbsolutePath(directory); }
        catch (ArgumentException) { return null; }
        return directory;
    }

    public static void ValidateAbsolutePath(string absoluteRemotePath)
    {
        if (string.IsNullOrEmpty(absoluteRemotePath) || absoluteRemotePath[0] != '/' ||
            absoluteRemotePath.Length > 32_768 || absoluteRemotePath.Any(char.IsControl) ||
            absoluteRemotePath.Contains('\u2028') || absoluteRemotePath.Contains('\u2029'))
            throw new ArgumentException("Enter an absolute remote path without control characters.",
                nameof(absoluteRemotePath));
    }
}
