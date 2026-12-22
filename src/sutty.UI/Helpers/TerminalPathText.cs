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

    // OSC titles are controlled by the remote program and never identify a connection.
    public static (string Label, string Tooltip) TabIdentity(string endpoint, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return (endpoint, endpoint);
        var label = name.Trim();
        return (label, $"{label} · {endpoint}");
    }

    public static string ReceivedPath(string? path)
    {
        if (path is not { Length: > 0 and <= 4096 }) return "";
        var text = new StringBuilder(path.Length);
        foreach (var rune in path.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                continue;
            text.Append(rune.ToString());
        }
        return text.ToString().Trim();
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
