namespace sutty.Platform.Mac.Terminal;

/// <summary>
/// One login shell on this Mac. Like Terminal.app, Sutty starts it with a leading dash in
/// argv[0] so ~/.zprofile and path_helper run. An app opened from Finder otherwise has only
/// the minimal launchd PATH.
/// </summary>
public sealed record MacShell
{
    private MacShell(string path) => Path = path;

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);

    public static MacShell Zsh { get; } = new("/bin/zsh");
    public static MacShell Bash { get; } = new("/bin/bash");

    /// <summary>The account's own shell when the system lists it as a login shell, otherwise zsh.</summary>
    public static MacShell Default
    {
        get
        {
            string[] allowed;
            try { allowed = File.ReadAllLines("/etc/shells"); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { allowed = []; }
            return Resolve(Environment.GetEnvironmentVariable("SHELL"), allowed, File.Exists);
        }
    }

    /// <summary>
    /// SHELL is only a preference. A value outside /etc/shells never becomes the program to run.
    /// </summary>
    public static MacShell Resolve(string? preferred, IEnumerable<string> allowed, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        ArgumentNullException.ThrowIfNull(exists);
        return preferred is { Length: > 1 } && preferred[0] == '/' &&
            allowed.Any(line => line.Trim() == preferred) && exists(preferred)
                ? new(preferred)
                : Zsh;
    }
}
