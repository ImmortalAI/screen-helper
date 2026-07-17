using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;
using Markdig;
using XamlMath;

// WPF and Markdig both define Block / Inline / Table / TableRow / TableCell, so the Markdig
// side is aliased and `System.Windows.Documents` is imported plainly.
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;
using MdContainerInline = Markdig.Syntax.Inlines.ContainerInline;
using MdTable = Markdig.Extensions.Tables.Table;
using MdTableRow = Markdig.Extensions.Tables.TableRow;
using MdTableCell = Markdig.Extensions.Tables.TableCell;
using ParagraphBlock = Markdig.Syntax.ParagraphBlock;
using HeadingBlock = Markdig.Syntax.HeadingBlock;
using ListBlock = Markdig.Syntax.ListBlock;
using ListItemBlock = Markdig.Syntax.ListItemBlock;
using QuoteBlock = Markdig.Syntax.QuoteBlock;
using CodeBlock = Markdig.Syntax.CodeBlock;
using LeafBlock = Markdig.Syntax.LeafBlock;
using ThematicBreakBlock = Markdig.Syntax.ThematicBreakBlock;
using LiteralInline = Markdig.Syntax.Inlines.LiteralInline;
using EmphasisInline = Markdig.Syntax.Inlines.EmphasisInline;
using CodeInline = Markdig.Syntax.Inlines.CodeInline;
using LinkInline = Markdig.Syntax.Inlines.LinkInline;
using LineBreakInline = Markdig.Syntax.Inlines.LineBreakInline;
using AutolinkInline = Markdig.Syntax.Inlines.AutolinkInline;
using MathInline = Markdig.Extensions.Mathematics.MathInline;
using MathBlock = Markdig.Extensions.Mathematics.MathBlock;

namespace ScreenHelper.Ui.Rendering;

/// <summary>
/// Converts a Markdown answer into a WPF <see cref="FlowDocument"/> styled for the dark
/// popup, rendering <c>$...$</c> / <c>$$...$$</c> math via <see cref="MathRenderer"/>.
/// Everything is drawn by WPF itself — no child HWND — so the window stays excluded
/// from screen capture.
/// </summary>
internal static class MarkdownFlowRenderer
{
    private const double BaseFontSize = 14;
    private const double InlineMathScale = 16;
    private const double DisplayMathScale = 19;

    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");

    private static readonly Brush TextBrush = Frozen(Color.FromRgb(0xEA, 0xF2, 0xF8));
    private static readonly Brush MutedBrush = Frozen(Color.FromRgb(0x9A, 0xA7, 0xB4));
    private static readonly Brush AccentBrush = Frozen(Color.FromRgb(0x4F, 0xC3, 0xF7));
    private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xFF, 0x9E, 0x9E));
    private static readonly Brush CodeBackBrush = Frozen(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
    private static readonly Brush RuleBrush = Frozen(Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF));

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseMathematics()    // $...$ and $$...$$
        .UseEmphasisExtras() // ~~strike~~, ^sup^, ~sub~
        .UsePipeTables()
        .UseAutoLinks()
        .Build();

    /// <summary>Renders Markdown; falls back to plain text if anything goes wrong.</summary>
    public static FlowDocument Render(string markdown)
    {
        var document = CreateDocument();
        try
        {
            var ast = Markdig.Markdown.Parse(LatexDelimiters.Normalize(markdown ?? string.Empty), Pipeline);
            foreach (var block in ast)
                Append(document.Blocks, ConvertBlock(block));

            if (document.Blocks.Count == 0)
                document.Blocks.Add(PlainParagraph(markdown ?? string.Empty, TextBrush));
        }
        catch (Exception)
        {
            // A rendering bug must never hide the answer the user is waiting for.
            document.Blocks.Clear();
            document.Blocks.Add(PlainParagraph(markdown ?? string.Empty, TextBrush));
        }
        return document;
    }

    /// <summary>Errors are plain text — never Markdown.</summary>
    public static FlowDocument RenderError(string message)
    {
        var document = CreateDocument();
        document.Blocks.Add(PlainParagraph(message, ErrorBrush));
        return document;
    }

    // ----- Document scaffolding -----

    private static FlowDocument CreateDocument() => new()
    {
        FontFamily = UiFont,
        FontSize = BaseFontSize,
        Foreground = TextBrush,
        Background = Brushes.Transparent,
        PagePadding = new Thickness(0),
        TextAlignment = TextAlignment.Left, // default is Justify, which looks wrong here
        LineHeight = BaseFontSize * 1.45,
    };

    private static Paragraph PlainParagraph(string text, Brush brush) =>
        new(new Run(text)) { Foreground = brush, Margin = new Thickness(0) };

    private static void Append(BlockCollection target, Block? block)
    {
        if (block != null)
            target.Add(block);
    }

    // ----- Blocks -----

    private static Block? ConvertBlock(MdBlock block) => block switch
    {
        // MathBlock derives from FencedCodeBlock -> CodeBlock, so it must be matched first.
        MathBlock math => ConvertMathBlock(math),
        HeadingBlock heading => ConvertHeading(heading),
        ParagraphBlock paragraph => ConvertParagraph(paragraph),
        ListBlock list => ConvertList(list),
        QuoteBlock quote => ConvertQuote(quote),
        CodeBlock code => ConvertCode(code),
        MdTable table => ConvertTable(table),
        ThematicBreakBlock => ConvertRule(),
        _ => null, // HtmlBlock, LinkReferenceDefinition, ...
    };

    private static Block ConvertHeading(HeadingBlock heading)
    {
        var paragraph = new Paragraph
        {
            FontSize = heading.Level switch { 1 => 19, 2 => 17, 3 => 15.5, _ => 14.5 },
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            Margin = new Thickness(0, 10, 0, 4),
        };
        AddInlines(paragraph.Inlines, heading.Inline);
        return paragraph;
    }

    private static Block ConvertParagraph(ParagraphBlock block)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        AddInlines(paragraph.Inlines, block.Inline);
        return paragraph;
    }

    private static Block ConvertList(ListBlock block)
    {
        var list = new List
        {
            MarkerStyle = block.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(18, 0, 0, 0),
            MarkerOffset = 4,
        };

        if (block.IsOrdered && int.TryParse(block.OrderedStart, out int start) && start >= 1)
            list.StartIndex = start;

        foreach (var child in block)
        {
            if (child is not ListItemBlock itemBlock)
                continue;

            var item = new ListItem();
            foreach (var itemChild in itemBlock)
                Append(item.Blocks, Tighten(ConvertBlock(itemChild)));

            if (item.Blocks.Count == 0)
                item.Blocks.Add(new Paragraph());

            list.ListItems.Add(item);
        }
        return list;
    }

    /// <summary>Drops the trailing gap so list items don't get double-spaced.</summary>
    private static Block? Tighten(Block? block)
    {
        if (block is Paragraph paragraph)
            paragraph.Margin = new Thickness(0, 0, 0, 2);
        return block;
    }

    private static Block ConvertQuote(QuoteBlock block)
    {
        var section = new Section
        {
            BorderBrush = AccentBrush,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(10, 0, 0, 0),
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = MutedBrush,
        };
        foreach (var child in block)
            Append(section.Blocks, ConvertBlock(child));

        if (section.Blocks.Count == 0)
            section.Blocks.Add(new Paragraph());

        return section;
    }

    private static Block ConvertCode(CodeBlock block) => new Paragraph(new Run(GetText(block)))
    {
        FontFamily = MonoFont,
        FontSize = BaseFontSize - 1,
        Foreground = TextBrush,
        Background = CodeBackBrush,
        Padding = new Thickness(10, 8, 10, 8),
        Margin = new Thickness(0, 0, 0, 8),
        LineHeight = (BaseFontSize - 1) * 1.35,
    };

    private static Block ConvertRule() => new BlockUIContainer(
        new Border { Height = 1, Background = RuleBrush })
    {
        Margin = new Thickness(0, 4, 0, 10),
    };

    private static Block ConvertMathBlock(MathBlock block)
    {
        string latex = GetText(block);
        var visual = MathRenderer.TryRender(latex, DisplayMathScale, TextBrush, TexStyle.Display);

        if (visual == null)
            return ConvertCode(block); // unsupported LaTeX: show the source instead of nothing

        visual.HorizontalAlignment = HorizontalAlignment.Center;
        return new BlockUIContainer(visual) { Margin = new Thickness(0, 4, 0, 10) };
    }

    private static Block ConvertTable(MdTable mdTable)
    {
        var rows = mdTable.OfType<MdTableRow>().ToList();
        int columns = rows.Count == 0 ? 0 : rows.Max(row => row.Count);
        if (columns == 0)
            return new Paragraph();

        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 10) };
        for (int i = 0; i < columns; i++)
            table.Columns.Add(new TableColumn());

        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        foreach (var mdRow in rows)
        {
            var row = new TableRow();
            if (mdRow.IsHeader)
            {
                row.FontWeight = FontWeights.SemiBold;
                row.Background = CodeBackBrush;
            }

            foreach (var cellChild in mdRow)
            {
                if (cellChild is not MdTableCell mdCell)
                    continue;

                var cell = new TableCell
                {
                    BorderBrush = RuleBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 5, 8, 5),
                };
                foreach (var blockChild in mdCell)
                    Append(cell.Blocks, Tighten(ConvertBlock(blockChild)));

                if (cell.Blocks.Count == 0)
                    cell.Blocks.Add(new Paragraph());

                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        return table;
    }

    private static string GetText(LeafBlock block) => block.Lines.ToString() ?? string.Empty;

    // ----- Inlines -----

    private static void AddInlines(InlineCollection target, MdContainerInline? container)
    {
        if (container == null)
            return;

        foreach (var inline in container)
            AddInline(target, inline);
    }

    private static void AddInline(InlineCollection target, MdInline inline)
    {
        switch (inline)
        {
            case LiteralInline literal:
                target.Add(new Run(literal.Content.ToString()));
                break;

            case MathInline math:
                AddMath(target, math.Content.ToString());
                break;

            case CodeInline code:
                target.Add(new Run(code.Content)
                {
                    FontFamily = MonoFont,
                    FontSize = BaseFontSize - 1,
                    Background = CodeBackBrush,
                });
                break;

            case EmphasisInline emphasis:
                var span = CreateEmphasis(emphasis);
                AddInlines(span.Inlines, emphasis);
                target.Add(span);
                break;

            case LinkInline link:
                AddLink(target, link);
                break;

            case AutolinkInline autolink:
                AddHyperlink(target, autolink.Url, autolink.Url);
                break;

            case LineBreakInline lineBreak:
                target.Add(lineBreak.IsHard ? (Inline)new LineBreak() : new Run(" "));
                break;

            // Must stay last: EmphasisInline/LinkInline also derive from ContainerInline.
            case MdContainerInline container:
                AddInlines(target, container);
                break;

            default:
                break; // HtmlInline and friends: ignored
        }
    }

    private static Span CreateEmphasis(EmphasisInline emphasis) => emphasis.DelimiterChar switch
    {
        '~' when emphasis.DelimiterCount == 2 => new Span { TextDecorations = TextDecorations.Strikethrough },
        '~' => new Span { BaselineAlignment = BaselineAlignment.Subscript, FontSize = BaseFontSize * 0.75 },
        '^' => new Span { BaselineAlignment = BaselineAlignment.Superscript, FontSize = BaseFontSize * 0.75 },
        _ when emphasis.DelimiterCount >= 2 => new Bold(),
        _ => new Italic(),
    };

    private static void AddMath(InlineCollection target, string latex)
    {
        var visual = MathRenderer.TryRender(latex, InlineMathScale, TextBrush, TexStyle.Text);
        if (visual == null)
        {
            target.Add(new Run(latex) { FontFamily = MonoFont, Foreground = MutedBrush });
            return;
        }
        target.Add(new InlineUIContainer(visual) { BaselineAlignment = BaselineAlignment.Center });
    }

    private static void AddLink(InlineCollection target, LinkInline link)
    {
        if (link.IsImage)
        {
            // Remote images are never fetched — show the alt text instead.
            var caption = new Span { Foreground = MutedBrush, FontStyle = FontStyles.Italic };
            AddInlines(caption.Inlines, link);
            if (caption.Inlines.Count == 0)
                caption.Inlines.Add(new Run("изображение"));
            target.Add(new Run("[") { Foreground = MutedBrush });
            target.Add(caption);
            target.Add(new Run("]") { Foreground = MutedBrush });
            return;
        }

        var hyperlink = BuildHyperlink(link.Url);
        AddInlines(hyperlink.Inlines, link);
        if (hyperlink.Inlines.Count == 0)
            hyperlink.Inlines.Add(new Run(link.Url ?? string.Empty));
        target.Add(hyperlink);
    }

    private static void AddHyperlink(InlineCollection target, string? url, string text)
    {
        var hyperlink = BuildHyperlink(url);
        hyperlink.Inlines.Add(new Run(text));
        target.Add(hyperlink);
    }

    private static Hyperlink BuildHyperlink(string? url)
    {
        var hyperlink = new Hyperlink { Foreground = AccentBrush, TextDecorations = null };
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            hyperlink.NavigateUri = uri;
            hyperlink.RequestNavigate += OnRequestNavigate;
        }
        return hyperlink;
    }

    private static void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // No browser / blocked scheme: nothing useful to do from a HUD popup.
        }
        e.Handled = true;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
