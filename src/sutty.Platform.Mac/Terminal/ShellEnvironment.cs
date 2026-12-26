using System.Collections;
using System.Globalization;

namespace sutty.Platform.Mac.Terminal;

/// <summary>The environment block of a local shell.</summary>
public static class ShellEnvironment
{
    private const string FallbackLocale = "en_US.UTF-8";

    public static Dictionary<string, string> Create(MacShell shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry is { Key: string { Length: > 0 } key, Value: string value })
                result[key] = value;
        }

        result["TERM"] = "xterm-256color";
        result["COLORTERM"] = "truecolor";
        result["TERM_PROGRAM"] = "Sutty";
        result["SHELL"] = shell.Path;
        // Sizes belong to the terminal. Stale values from a parent terminal override them.
        result.Remove("COLUMNS");
        result.Remove("LINES");
        result.Remove("TERM_PROGRAM_VERSION");
        result.Remove("TERM_SESSION_ID");

        // Finder starts apps without a locale, which leaves shells in the C locale where
        // Korean text is shown as escapes.
        if (!HasValue(result, "LC_ALL") && !HasValue(result, "LC_CTYPE") && !HasValue(result, "LANG"))
            result["LANG"] = LocaleFor(CultureInfo.CurrentCulture.Name, Directory.Exists);
        return result;
    }

    /// <summary>
    /// macOS lets language and region differ (en_KR), and such a pair often has no locale data.
    /// </summary>
    public static string LocaleFor(string cultureName, Func<string, bool> localeExists)
    {
        ArgumentNullException.ThrowIfNull(cultureName);
        ArgumentNullException.ThrowIfNull(localeExists);
        var candidate = cultureName.Replace('-', '_') + ".UTF-8";
        return cultureName.Length > 0 && cultureName.All(value => char.IsAsciiLetterOrDigit(value) || value == '-') &&
            localeExists("/usr/share/locale/" + candidate)
                ? candidate
                : FallbackLocale;
    }

    private static bool HasValue(Dictionary<string, string> environment, string name) =>
        environment.TryGetValue(name, out var value) && value.Length > 0;
}
