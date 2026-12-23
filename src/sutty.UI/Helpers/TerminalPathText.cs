using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace sutty.UI.Helpers;

/// <summary>
/// Pure text rules for tab names and the working-directory label under the tab strip. The directory comes
/// from what the shell already reports: the window title of an SSH or Telnet shell, or the
/// prompt marker of a local shell. Nothing here reads terminal output or runs a command.
/// </summary>
public static class TerminalPathText
{
    public const string Ellipsis = "…";

    /// <summary>
    /// Tab name, in order: the name the user gave the connection, the host name the shell
    /// reported, then the endpoint. The address in parentheses is always the one this tab
    /// connects to. A remote title can never replace it.
    /// </summary>
    public static (string Label, string Tooltip) TabIdentity(
        string endpoint, string? name, string? remoteHost = null)
    {
        var label = !string.IsNullOrWhiteSpace(name) ? name.Trim() : remoteHost?.Trim() ?? "";
        var address = Address(endpoint);
        if (label.Length == 0 || label.Equals(address, StringComparison.OrdinalIgnoreCase) ||
            label.Equals(endpoint, StringComparison.OrdinalIgnoreCase))
            return (endpoint, endpoint);
        if (!ContainsAddress(label, address)) label = $"{label} ({address})";
        return (label, $"{label} · {endpoint}");
    }

    /// <summary>
    /// The name the user chose, or empty. Saving a host without a name stores
    /// <c>user@host</c>, which is not a chosen name.
    /// </summary>
    public static string CustomName(string? name, string? user, string host)
    {
        var text = name?.Trim() ?? "";
        return text.Equals($"{user?.Trim()}@{host.Trim()}", StringComparison.OrdinalIgnoreCase) ? "" : text;
    }

    /// <summary>A host name from a shell title. An address or localhost names no host.</summary>
    public static string ReceivedHost(string? host) =>
        host is { Length: > 0 and <= 253 } &&
        host.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_') &&
        !IPAddress.TryParse(host, out _) &&
        !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
        !host.StartsWith("localhost.", StringComparison.OrdinalIgnoreCase)
            ? host : "";

    // "192.0.2.10:22" and "[2001:db8::1]:22" without the port and brackets.
    private static string Address(string endpoint)
    {
        var port = endpoint.LastIndexOf(':');
        return (port < 0 ? endpoint : endpoint[..port]).Trim('[', ']');
    }

    // 10.0.0.1 is not part of 10.0.0.12.
    private static bool ContainsAddress(string label, string address)
    {
        if (address.Length == 0) return true;
        static bool Joins(char character) => char.IsLetterOrDigit(character) || character is '.' or '-';
        for (var at = label.IndexOf(address, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = label.IndexOf(address, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + address.Length;
            if ((at == 0 || !Joins(label[at - 1])) && (end == label.Length || !Joins(label[end])))
                return true;
        }
        return false;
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
    /// Shortens the middle of a path: as much of the beginning as fits, an ellipsis, then the
    /// last directory. Without room for the last directory this is <see cref="FitTail"/>.
    /// </summary>
    public static string FitMiddle(string? path, double availableWidth, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        if (string.IsNullOrEmpty(path)) return "";
        if (availableWidth <= 0 || measure(path) <= availableWidth) return path;

        var last = path.TrimEnd('/', '\\').LastIndexOfAny(['/', '\\']);
        if (last <= 0 || measure(Ellipsis + path[last..]) > availableWidth)
            return FitTail(path, availableWidth, measure);

        // Longest beginning that fits. Zero is known to fit.
        var low = 0;
        var high = last - 1;
        while (low < high)
        {
            var middle = low + (high - low + 1) / 2;
            if (measure(Head(path, middle) + Ellipsis + path[last..]) <= availableWidth) low = middle;
            else high = middle - 1;
        }
        return Head(path, low) + Ellipsis + path[last..];
    }

    private static string Head(string path, int length) =>
        length > 0 && char.IsHighSurrogate(path[length - 1]) ? path[..(length - 1)] : path[..length];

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
