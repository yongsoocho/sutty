using sutty.Core.Plugins;

internal static class AiReplyMarkdownSelfTests
{
    public static void Run()
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("AI reply Markdown self-test failed: " + name);
        }
        static void Inline(string text, params AiInline[] expected) =>
            Check(AiReplyMarkdown.Inlines(text).SequenceEqual(expected), text);

        Inline("**없어요.** 저는", new("없어요.", true), new(" 저는"));
        Inline("모델은 **굵게**는", new("모델은 "), new("굵게", true), new("는"));
        Inline("`multipass .\\Links\\`는", new("multipass .\\Links\\", Code: true), new("는"));
        Inline("**use `a ** b` now**", new("use ", true), new("a ** b", true, true), new(" now", true));
        Inline("``a`b``", new AiInline("a`b", Code: true));
        // Terminal text that only looks like Markdown keeps every character.
        foreach (var literal in new[] { "rm *.log *.tmp", "__init__.py", "src/**/a and src/**/b", "2**3 and 4**5",
                     "**open", "`open", "a ** b ** c", "arr[0](x)", "[x](javascript:1)", "C:\\*\\x" })
            Inline(literal, new AiInline(literal));
        Inline("[docs](https://a.example/x)", new AiInline("docs (https://a.example/x)"));

        var blocks = AiReplyMarkdown.Parse("## 확인\n1. 첫째\n   - 안쪽\n     이어짐\n2. 둘째\n\n끝\n둘째 줄\n---\n> 인용\n> 계속");
        Check(blocks.Select(b => (b.Kind, b.Level, b.Marker, string.Concat(b.Inlines.Select(i => i.Text)))).SequenceEqual(new[]
        {
            (AiBlockKind.Heading, 2, "", "확인"), (AiBlockKind.ListItem, 0, "1.", "첫째"),
            (AiBlockKind.ListItem, 1, "•", "안쪽\n이어짐"), (AiBlockKind.ListItem, 0, "2.", "둘째"),
            (AiBlockKind.Paragraph, 0, "", "끝\n둘째 줄"), (AiBlockKind.Rule, 0, "", ""), (AiBlockKind.Quote, 0, "", "인용\n계속")
        }), "blocks");
        foreach (var literal in new[] { "* * * * * /bin/backup", "* * * * *", "-rw-r--r-- 1 root", "ps | grep x", "" })
            Check(AiReplyMarkdown.Parse(literal) is [{ Kind: AiBlockKind.Paragraph } only] &&
                  string.Concat(only.Inlines.Select(i => i.Text)) == literal, literal);

        var table = AiReplyMarkdown.Parse("| 이름 | 명령 |\n|---|:-:|\n| a | `x | y` |\n| b |\n| c | d | e |\n뒤");
        Check(table is [{ Kind: AiBlockKind.Table, Rows.Count: 4 }, { Kind: AiBlockKind.Paragraph }], "table");
        string Cell(int row, int column) => string.Concat(table[0].Rows![row][column].Select(i => i.Text));
        Check(Cell(1, 1) == "x | y" && Cell(2, 1) == "" && Cell(3, 1) == "d | e", "table cells");

        // Models break a line inside a cell with <br>. Elsewhere, and in code, it is text like any other.
        table = AiReplyMarkdown.Parse("| 이름 | IPv4 |\n|---|---|\n| k8s | 172.28.81.191<br>10.244.0.0 <BR /> **a<br/>b** |\n| `x<br>y` | <broken> |");
        Check(Cell(1, 1) == "172.28.81.191\n10.244.0.0\na\nb" && Cell(2, 0) == "x<br>y" && Cell(2, 1) == "<broken>", "line breaks in table cells");
        Check(AiReplyMarkdown.LongestLine(table[0].Rows![1][1]) == 13 && AiReplyMarkdown.LongestLine(table[0].Rows![0][0]) == 4 &&
              AiReplyMarkdown.LongestLine([]) == 0, "a column is as wide as its longest line");
        Inline("a<br>b", new AiInline("a<br>b"));

        // A reply of the maximum size must not stall the window.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var part in new[] { "**a ", "`a ``b ", "[a", "| ", "- ", "**a `b** " })
            AiReplyMarkdown.Parse(string.Concat(Enumerable.Repeat(part, 262_144 / part.Length)));
        Check(watch.Elapsed < TimeSpan.FromSeconds(10), "large reply");
    }
}