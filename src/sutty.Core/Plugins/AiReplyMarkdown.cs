using System.Text;
using System.Text.RegularExpressions;

namespace sutty.Core.Plugins;

public enum AiBlockKind { Paragraph, Heading, ListItem, Quote, Rule, Table }

public sealed record AiInline(string Text, bool Bold = false, bool Code = false);

/// <summary>One block of prose. Level is the heading level, or the nesting depth of a list item.</summary>
public sealed record AiBlock(AiBlockKind Kind, IReadOnlyList<AiInline> Inlines, int Level = 0, string Marker = "",
    IReadOnlyList<IReadOnlyList<IReadOnlyList<AiInline>>>? Rows = null);

/// <summary>
/// Reads the Markdown that chat models commonly use, for display only. Single * and _ stay literal,
/// because terminal answers contain globs and names such as *.log and __init__. A spaced row of * is a
/// cron schedule, not a rule or a list.
/// </summary>
public static partial class AiReplyMarkdown
{
    [GeneratedRegex(@"^ {0,3}(#{1,6})\s+(.+)$")] private static partial Regex Heading();
    [GeneratedRegex(@"^(\s*)([-*+•]|\d{1,9}[.)])\s+(?!\*\s)(\S.*)$")] private static partial Regex ListItem();
    [GeneratedRegex(@"^ {0,3}(?:-{3,}|\*{3,}|_{3,})$")] private static partial Regex Rule();
    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(?:\|\s*:?-+:?\s*)*\|?\s*$")] private static partial Regex TableDivider();
    [GeneratedRegex(@"[ \t]*<br[ \t]*/?>[ \t]*", RegexOptions.IgnoreCase)] private static partial Regex LineBreak();

    public static IReadOnlyList<AiBlock> Parse(string prose)
    {
        ArgumentNullException.ThrowIfNull(prose);
        var blocks = new List<AiBlock>();
        var text = new List<string>();
        var kind = AiBlockKind.Paragraph;
        int level = 0;
        string marker = "";
        var indents = new Stack<int>();

        void Flush()
        {
            if (text.Count > 0) blocks.Add(new AiBlock(kind, Inlines(string.Join('\n', text)), level, marker));
            text.Clear();
            (kind, level, marker) = (AiBlockKind.Paragraph, 0, "");
        }

        var lines = prose.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd();
            if (line.Length == 0) { Flush(); continue; }

            if (Rule().IsMatch(line))
            {
                Flush();
                blocks.Add(new AiBlock(AiBlockKind.Rule, []));
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                Flush();
                indents.Clear();
                (kind, level) = (AiBlockKind.Heading, heading.Groups[1].Length);
                text.Add(heading.Groups[2].Value);
                Flush();
            }
            else if (ListItem().Match(line) is { Success: true } item)
            {
                Flush();
                int indent = item.Groups[1].Length;
                while (indents.TryPeek(out int outer) && outer >= indent) indents.Pop();
                (kind, level) = (AiBlockKind.ListItem, indents.Count);
                marker = char.IsAsciiDigit(item.Groups[2].Value[0]) ? item.Groups[2].Value : "•";
                indents.Push(indent);
                text.Add(item.Groups[3].Value);
            }
            else if (line.TrimStart() is ['>', .. var quoted])
            {
                if (kind != AiBlockKind.Quote) Flush();
                kind = AiBlockKind.Quote;
                text.Add(quoted.Trim());
            }
            else if (line.Contains('|') && i + 1 < lines.Length && lines[i + 1].Contains('|') &&
                     TableDivider().IsMatch(lines[i + 1]) && Cells(line) is var header &&
                     Cells(lines[i + 1]).Count == header.Count)
            {
                Flush();
                var rows = new List<IReadOnlyList<IReadOnlyList<AiInline>>> { Row(header, header.Count) };
                for (i += 2; i < lines.Length && lines[i].Contains('|'); i++) rows.Add(Row(Cells(lines[i]), header.Count));
                i--;
                blocks.Add(new AiBlock(AiBlockKind.Table, [], Rows: rows));
            }
            else
            {
                if (kind == AiBlockKind.Quote) Flush();
                // An unindented line after a blank one ends the list.
                if (text.Count == 0 && !char.IsWhiteSpace(line[0])) indents.Clear();
                text.Add(kind == AiBlockKind.ListItem ? line.TrimStart() : line);
            }
        }
        Flush();
        return blocks.Count > 0 ? blocks : [new AiBlock(AiBlockKind.Paragraph, [new AiInline(prose)])];
    }

    // Extra cells join the last column, so no text is dropped.
    private static IReadOnlyList<IReadOnlyList<AiInline>> Row(List<string> cells, int columns)
    {
        if (cells.Count > columns)
            cells = [.. cells.Take(columns - 1), string.Join(" | ", cells.Skip(columns - 1))];
        while (cells.Count < columns) cells.Add("");
        return [.. cells.Select(CellInlines)];
    }

    // A row is one line of text, so models write <br> where a cell goes on in a new line. In a code span it is code.
    private static IReadOnlyList<AiInline> CellInlines(string cell) =>
        [.. Inlines(cell).Select(inline => inline.Code ? inline : inline with { Text = LineBreak().Replace(inline.Text, "\n") })];

    /// <summary>How many Latin letters wide the longest line of a cell is. A Hangul letter takes about two.</summary>
    public static int LongestLine(IReadOnlyList<AiInline> cell) =>
        string.Concat(cell.Select(inline => inline.Text)).Split('\n').Max(line => line.Sum(c => c >= '\u1100' ? 2 : 1));

    private static List<string> Cells(string line)
    {
        line = line.Trim();
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool code = false;
        for (int i = line.StartsWith('|') ? 1 : 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && line[i + 1] == '|') { cell.Append('|'); i++; continue; }
            // A pipe inside a code span belongs to the command. An unpaired backtick is plain text.
            if (c == '`') code = !code && line.IndexOf('`', i + 1) >= 0;
            if (c == '|' && !code) { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else cell.Append(c);
        }
        if (cell.Length > 0 || cells.Count == 0) cells.Add(cell.ToString().Trim());
        return cells;
    }

    public static IReadOnlyList<AiInline> Inlines(string text) => Inlines(text, false);

    private static List<AiInline> Inlines(string text, bool bold)
    {
        var result = new List<AiInline>();
        var plain = new StringBuilder();
        var unclosedTicks = new HashSet<int>();
        bool unclosedBold = bold;

        void Flush()
        {
            if (plain.Length > 0) result.Add(new AiInline(plain.ToString(), bold));
            plain.Clear();
        }

        for (int i = 0; i < text.Length;)
        {
            if (text[i] == '`')
            {
                int ticks = TickRun(text, i);
                int close = unclosedTicks.Contains(ticks) ? -1 : CloseTicks(text, i + ticks, ticks);
                if (close < 0)
                {
                    unclosedTicks.Add(ticks);
                    plain.Append('`', ticks);
                    i += ticks;
                    continue;
                }
                Flush();
                string code = text[(i + ticks)..close];
                if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ') code = code[1..^1];
                result.Add(new AiInline(code, bold, true));
                i = close + ticks;
            }
            else if (!unclosedBold && OpensBold(text, i))
            {
                int close = CloseBold(text, i + 2);
                if (close < 0) { unclosedBold = true; continue; }
                Flush();
                result.AddRange(Inlines(text[(i + 2)..close], true));
                i = close + 2;
            }
            else if (text[i] == '[' && Link(text, i) is var (label, target, end))
            {
                // The address stays visible, because the label alone could hide where it leads.
                plain.Append(label == target ? target : $"{label} ({target})");
                i = end;
            }
            else plain.Append(text[i++]);
        }
        Flush();
        return result;
    }

    private static int TickRun(string text, int start)
    {
        int end = start;
        while (end < text.Length && text[end] == '`') end++;
        return end - start;
    }

    private static int CloseTicks(string text, int from, int ticks)
    {
        for (int i = text.IndexOf('`', from); i >= 0; i = i < text.Length ? text.IndexOf('`', i) : -1)
        {
            int run = TickRun(text, i);
            if (run == ticks) return i;
            i += run;
        }
        return -1;
    }

    // Leaves path globs (src/**/x) and powers (2**3) alone. A Hangul letter may touch the markers.
    private static bool OpensBold(string text, int i) =>
        i + 2 < text.Length && text[i] == '*' && text[i + 1] == '*' &&
        !char.IsWhiteSpace(text[i + 2]) && text[i + 2] is not ('/' or '\\' or '*') &&
        (i == 0 || !(char.IsAsciiLetterOrDigit(text[i - 1]) || text[i - 1] is '/' or '\\' or '*'));

    private static int CloseBold(string text, int from)
    {
        for (int i = from; i + 1 < text.Length; i++)
        {
            if (text[i] == '`')
            {
                int ticks = TickRun(text, i);
                int close = CloseTicks(text, i + ticks, ticks);
                // An unpaired backtick makes the rest ambiguous: leave it literal.
                if (close < 0) return -1;
                i = close + ticks - 1;
            }
            else if (text[i] == '*' && text[i + 1] == '*' && i > from &&
                     !char.IsWhiteSpace(text[i - 1]) && text[i - 1] is not ('/' or '\\'))
                return i;
        }
        return -1;
    }

    private static (string Label, string Target, int End)? Link(string text, int start)
    {
        int middle = text.IndexOf("](", start, Math.Min(300, text.Length - start), StringComparison.Ordinal);
        if (middle <= start + 1) return null;
        string label = text[(start + 1)..middle];
        int end = text.IndexOf(')', middle, Math.Min(2000, text.Length - middle));
        if (end < 0 || label.AsSpan().IndexOfAny('[', '\n', '`') >= 0) return null;
        string target = text[(middle + 2)..end];
        return target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? (label, target, end + 1) : null;
    }
}
