using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Plugins;
using sutty.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using static sutty.UI.Helpers.Loc;

namespace sutty.UI.Views;

// Draws a reply. Copying always uses the original text, never what is drawn here.
public sealed partial class AssistantPanel
{
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    private void AddReplySegment(StackPanel answer, AiReplySegment segment)
    {
        if (segment.IsCode)
        {
            answer.Children.Add(CodeBlock(segment));
            return;
        }
        // Neighbouring blocks share one text control, so a selection can span paragraphs.
        RichTextBlock? prose = null;
        foreach (var block in AiReplyMarkdown.Parse(segment.Text))
        {
            if (block.Kind is AiBlockKind.Rule or AiBlockKind.Table)
            {
                prose = null;
                answer.Children.Add(block.Rows is { } rows ? Table(rows) : new Border { Style = (Style)Resources["ReplyRule"] });
                continue;
            }
            if (block.Kind == AiBlockKind.Quote)
            {
                prose = null;
                var quote = Prose();
                quote.Blocks.Add(ProseParagraph(block, quote));
                answer.Children.Add(new Border { Style = (Style)Resources["Quote"], Child = quote });
                continue;
            }
            if (prose is null) answer.Children.Add(prose = Prose());
            prose.Blocks.Add(ProseParagraph(block, prose));
        }
    }

    private RichTextBlock Prose()
    {
        var prose = new RichTextBlock { Style = (Style)Resources["RichProse"] };
        // A Run takes no style, so its color has to follow the theme by hand.
        prose.ActualThemeChanged += (_, _) =>
        {
            foreach (var run in prose.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<Run>())
                if (run.FontFamily?.Source == CodeFont.Source)
                    run.Foreground = ThemeResources.Brush(prose, "AccentTeal");
        };
        return prose;
    }

    private Paragraph ProseParagraph(AiBlock block, RichTextBlock owner)
    {
        bool first = owner.Blocks.Count == 0;
        var paragraph = new Paragraph { Margin = new Thickness(0, first ? 0 : 10, 0, 0) };
        switch (block.Kind)
        {
            case AiBlockKind.Heading:
                paragraph.FontSize = block.Level switch { 1 => 18, 2 => 16, _ => 15 };
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.Margin = new Thickness(0, first ? 0 : 16, 0, 0);
                break;
            case AiBlockKind.ListItem:
                // The marker hangs to the left of the wrapped lines.
                double hang = block.Marker == "•" ? 16 : 8 * block.Marker.Length + 6;
                paragraph.Margin = new Thickness(hang + 18 * Math.Min(block.Level, 4), first ? 0 : 5, 0, 0);
                paragraph.TextIndent = -hang;
                paragraph.Inlines.Add(new Run { Text = block.Marker + "\u00A0\u00A0" });
                break;
        }
        AddInlines(paragraph, block.Inlines, owner);
        return paragraph;
    }

    private static void AddInlines(Paragraph paragraph, IReadOnlyList<AiInline> inlines, FrameworkElement scope)
    {
        foreach (var inline in inlines)
        {
            var lines = inline.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) paragraph.Inlines.Add(new LineBreak());
                if (lines[i].Length == 0) continue;
                var run = new Run { Text = lines[i] };
                if (inline.Bold) run.FontWeight = FontWeights.SemiBold;
                if (inline.Code)
                {
                    run.FontFamily = CodeFont;
                    run.Foreground = ThemeResources.Brush(scope, "AccentTeal");
                }
                paragraph.Inlines.Add(run);
            }
        }
    }

    private Border Table(IReadOnlyList<IReadOnlyList<IReadOnlyList<AiInline>>> rows)
    {
        var grid = new Grid();
        for (int column = 0; column < rows[0].Count; column++)
        {
            // Wider text gets more room, but no column takes everything in a narrow panel.
            // The space around the text counts too, or a short column would get less than its word needs.
            int longest = Math.Clamp(rows.Max(row => AiReplyMarkdown.LongestLine(row[column])), 4, 24);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(longest * 8 + 21, GridUnitType.Star) });
        }
        for (int row = 0; row < rows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int column = 0; column < rows[row].Count; column++)
            {
                var text = Prose();
                text.FontSize = 13;
                var paragraph = new Paragraph();
                if (row == 0) paragraph.FontWeight = FontWeights.SemiBold;
                AddInlines(paragraph, rows[row][column], text);
                text.Blocks.Add(paragraph);
                var cell = new Border
                {
                    Style = (Style)Resources["TableCell"], Child = text,
                    BorderThickness = new Thickness(column > 0 ? 1 : 0, row > 0 ? 1 : 0, 0, 0)
                };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }
        return new Border { Style = (Style)Resources["TableFrame"], Child = grid };
    }

    private Border CodeBlock(AiReplySegment segment)
    {
        var header = new Grid { Style = (Style)Resources["CodeHeader"] };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = segment.Language.Length > 0 ? segment.Language : T("코드", "Code"),
            Style = (Style)Resources["CodeLanguage"], VerticalAlignment = VerticalAlignment.Center
        });
        var icon = new FontIcon { Style = (Style)Resources["CopyIcon"] };
        var copy = new Button { Style = (Style)Resources["CopyButton"], Content = icon };
        AutomationProperties.SetName(copy, T("코드 복사", "Copy code"));
        ToolTipService.SetToolTip(copy, T("코드 복사", "Copy code"));
        copy.Click += async (_, _) => await CopyAsync(segment.Text, icon);
        Grid.SetColumn(copy, 1);
        header.Children.Add(copy);

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(new TextBlock
        {
            Text = segment.Text, Style = (Style)Resources["CodeText"], Margin = new Thickness(12, 8, 12, 10)
        });
        return new Border { Style = (Style)Resources["CodeBlock"], Child = content };
    }

    // Only the name: the transcript does not keep the picture itself in memory.
    private Border SentFile(AiAttachment file)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new FontIcon { Glyph = file.IsImage ? "\uEB9F" : "\uE8A5", FontSize = 13 });
        row.Children.Add(new TextBlock { Text = file.Name, FontSize = 12, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis });
        return new Border { Style = (Style)Resources["SentFile"], Child = row };
    }
}