using System;
using System.Globalization;
using System.Text;

namespace sutty.UI.Helpers;

/// <summary>
/// Pure text rules for the working-directory label under the tab strip. The directory comes
/// from what the shell already reports: the window title of an SSH or Telnet shell, or the
/// prompt marker of a local shell. Nothing here reads terminal output or runs a command.
/// </summary>
public static class TerminalPathText
{
    public const string Ellipsis = "…";

    /// <summary>Removes control and formatting characters and limits the length to 256.</summary>
    public static string Clean(string? title)
    {
        if (string.IsNullOrEmpty(title)) return "";
        var text = new StringBuilder(Math.Min(title.Length, 256));
        foreach (var character in title)
        {
            if (text.Length == 256) break;
            if (char.IsControl(character) || char.GetUnicodeCategory(character) is
                    UnicodeCategory.Format or
                    UnicodeCategory.LineSeparator or
                    UnicodeCategory.ParagraphSeparator)
                continue;
            text.Append(character);
        }
        return text.ToString().Trim();
    }

    /// <summary>
    /// Splits a shell title such as <c>user@host: ~/src</c> or <c>user@host:/var/log</c> into
    /// the name for the tab and the directory. A title without that shape, for example the
    /// name of a running program, is returned whole with an empty directory.
    /// </summary>
    public static (string Name, string Path) SplitTitle(string? title)
    {
        var text = Clean(title);
        for (var index = text.IndexOf(':'); index >= 0; index = text.IndexOf(':', index + 1))
        {
            var rest = text.AsSpan(index + 1).TrimStart();
            if (rest.Length > 0 && (rest[0] == '/' || rest[0] == '~'))
                return (text[..index].Trim(), rest.ToString().Trim());
        }

        // Some prompts set the title to the directory alone.
        return text.Length > 0 && (text[0] == '/' || text[0] == '~') ? ("", text) : (text, "");
    }

    /// <summary>
    /// Returns <paramref name="path"/> when it fits <paramref name="availableWidth"/>, or the
    /// longest tail that fits behind a leading ellipsis, so the last directory stays visible.
    /// <paramref name="measure"/> must grow with the length of its text.
    /// </summary>
    public static string FitTail(string? path, double availableWidth, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        if (string.IsNullOrEmpty(path)) return "";
        if (availableWidth <= 0 || measure(path) <= availableWidth) return path;

        // Smallest start whose tail fits. Start 1 drops one character; path.Length drops all.
        var low = 1;
        var high = path.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (measure(Ellipsis + Tail(path, middle)) <= availableWidth) high = middle;
            else low = middle + 1;
        }
        return Ellipsis + Tail(path, low);
    }

    // Never cut a surrogate pair in half.
    private static string Tail(string path, int start) =>
        start < path.Length && char.IsLowSurrogate(path[start]) ? path[(start + 1)..] : path[start..];
}
