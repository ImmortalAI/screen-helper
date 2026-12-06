using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;
using Markdig;
using Markdig.Extensions.Mathematics;
using XamlMath;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;
using MdContainer = Markdig.Syntax.Inlines.ContainerInline;
using MdTable = Markdig.Extensions.Tables.Table;
using MdRow = Markdig.Extensions.Tables.TableRow;
using MdCell = Markdig.Extensions.Tables.TableCell;
using Markdig.Syntax.Inlines;
using CodeBlock = Markdig.Syntax.CodeBlock;
using HeadingBlock = Markdig.Syntax.HeadingBlock;
using ListBlock = Markdig.Syntax.ListBlock;
using ListItemBlock = Markdig.Syntax.ListItemBlock;
using ParagraphBlock = Markdig.Syntax.ParagraphBlock;
using QuoteBlock = Markdig.Syntax.QuoteBlock;
using ThematicBreakBlock = Markdig.Syntax.ThematicBreakBlock;
using Inline = System.Windows.Documents.Inline;

namespace ScreenHelper.Ui.Rendering;

// Parses an AST, never HTML or XAML. All visuals stay inside the shielded WPF window.
internal sealed class MarkdownFlowRenderer
{
    private const int MaxRichTextLength = 16_384;
    private const double BaseFontSize = 14;
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");
    private static readonly Brush TextBrush = Frozen(0xEAF2F8);
    private static readonly Brush MutedBrush = Frozen(0x9AA7B4);
    private static readonly Brush AccentBrush = Frozen(0x4FC3F7);
    private static readonly Brush ErrorBrush = Frozen(0xFF9E9E);
    private static readonly Brush CodeBackground = Frozen(0xFFFFFF, 0x28);
    private static readonly Brush RuleBrush = Frozen(0xFFFFFF, 0x3C);
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseLatexDelimiters()
        .UseMathematics()
        .UseEmphasisExtras()
        .UsePipeTables()
        .UseAutoLinks()
        .Build();

    private int _remainingFormulas = 48;
    private int _mathWork = 2 * MathRenderer.MaxFormulaLength * MathRenderer.MaxFormulaLength;

    public static FlowDocument Render(string markdown)
    {
        var document = CreateDocument(TextBrush);
        if (markdown.Length <= MaxRichTextLength)
        {
            var renderer = new MarkdownFlowRenderer();
            try
            {
                foreach (var block in Markdown.Parse(markdown, Pipeline))
                    AddBlock(document.Blocks, renderer.RenderBlock(block));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                document.Blocks.Clear();
            }
        }
        if (document.Blocks.Count == 0)
            document.Blocks.Add(new Paragraph(new Run(markdown)) { Margin = new Thickness(0) });
        return document;
    }

    public static FlowDocument RenderError(string message)
    {
        var document = CreateDocument(ErrorBrush);
        document.Blocks.Add(new Paragraph(new Run(message)) { Margin = new Thickness(0) });
        return document;
    }

    private static FlowDocument CreateDocument(Brush foreground) => new()
    {
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = BaseFontSize,
        Foreground = foreground,
        Background = Brushes.Transparent,
        PagePadding = new Thickness(0),
        TextAlignment = TextAlignment.Left,
    };

    private Block? RenderBlock(MdBlock block) => block switch
    {
        MathBlock math => RenderMathBlock(math),
        HeadingBlock heading => RenderHeading(heading),
        ParagraphBlock paragraph => RenderParagraph(paragraph),
        ListBlock list => RenderList(list),
        QuoteBlock quote => RenderQuote(quote),
        CodeBlock code => CodeParagraph(code.Lines.ToString()),
        MdTable table => RenderTable(table),
        ThematicBreakBlock => new BlockUIContainer(new Border { Height = 1, Background = RuleBrush })
            { Margin = new Thickness(0, 4, 0, 10) },
        _ => null, // Non-visible Markdown metadata such as link definitions.
    };

    private Paragraph RenderHeading(HeadingBlock heading)
    {
        var paragraph = new Paragraph
        {
            FontSize = heading.Level switch { 1 => 19, 2 => 17, 3 => 15.5, _ => 14.5 },
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 10, 0, 4),
        };
        AddInlines(paragraph.Inlines, heading.Inline);
        return paragraph;
    }

    private Block RenderParagraph(ParagraphBlock block)
    {
        if (block.Inline?.FirstChild is MathInline { DelimiterCount: 2, NextSibling: null } math)
        {
            var latex = math.Content.ToString();
            return DisplayMath(latex) ?? (Block)CodeParagraph(InlineMathSource(math, latex));
        }

        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        AddInlines(paragraph.Inlines, block.Inline);
        return paragraph;
    }

    private static Paragraph CodeParagraph(string text) => new(new Run(text))
    {
        FontFamily = MonoFont,
        FontSize = BaseFontSize - 1,
        Background = CodeBackground,
        Padding = new Thickness(10, 8, 10, 8),
        Margin = new Thickness(0, 0, 0, 8),
    };

    private Block RenderMathBlock(MathBlock block)
    {
        var latex = block.Lines.ToString();
        bool closed = block.ClosingFencedCharCount > 0;
        if (closed && DisplayMath(latex) is { } display)
            return display;

        var (open, close) = block.FencedChar == '[' ? (@"\[", @"\]") : ("$$", "$$");
        return CodeParagraph(closed ? $"{open}\n{latex}\n{close}" : $"{open}\n{latex}");
    }

    private BlockUIContainer? DisplayMath(string latex)
    {
        var visual = RenderMath(latex, 19, TexStyle.Display);
        if (visual == null)
            return null;

        visual.HorizontalAlignment = HorizontalAlignment.Center;
        return new BlockUIContainer(visual) { Margin = new Thickness(0, 4, 0, 10) };
    }

    private Image? RenderMath(string latex, double scale, TexStyle style)
    {
        if (latex.Length > MathRenderer.MaxFormulaLength || _remainingFormulas == 0)
            return null;
        int work = latex.Length * latex.Length;
        if (work > _mathWork)
            return null;

        _mathWork -= work;
        _remainingFormulas--;
        return MathRenderer.TryRender(latex, scale, TextBrush, style);
    }

    private Block RenderList(ListBlock block)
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

        foreach (var itemBlock in block.OfType<ListItemBlock>())
        {
            var item = new ListItem();
            foreach (var child in itemBlock)
                AddBlock(item.Blocks, RenderBlock(child), compact: true);
            list.ListItems.Add(item);
        }
        return list;
    }

    private Block RenderQuote(QuoteBlock block)
    {
        var section = new Section
        {
            Foreground = MutedBrush,
            BorderBrush = AccentBrush,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(10, 0, 0, 0),
            Margin = new Thickness(0, 0, 0, 8),
        };
        foreach (var child in block)
            AddBlock(section.Blocks, RenderBlock(child));
        return section;
    }

    private Block RenderTable(MdTable block)
    {
        var group = new TableRowGroup();
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 10) };
        table.RowGroups.Add(group);
        foreach (var rowBlock in block.OfType<MdRow>())
        {
            var row = new TableRow();
            if (rowBlock.IsHeader)
            {
                row.FontWeight = FontWeights.SemiBold;
                row.Background = CodeBackground;
            }
            foreach (var cellBlock in rowBlock.OfType<MdCell>())
            {
                var cell = new TableCell
                {
                    BorderBrush = RuleBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 5, 8, 5),
                };
                foreach (var child in cellBlock)
                    AddBlock(cell.Blocks, RenderBlock(child), compact: true);
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        return table;
    }

    private static void AddBlock(BlockCollection target, Block? block, bool compact = false)
    {
        if (block == null)
            return;
        if (compact && block is Paragraph paragraph)
            paragraph.Margin = new Thickness(0, 0, 0, 2);
        target.Add(block);
    }

    private void AddInlines(InlineCollection target, MdContainer? container)
    {
        if (container == null)
            return;
        foreach (MdInline inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()));
                    break;
                case HtmlEntityInline entity:
                    target.Add(new Run(entity.Transcoded.ToString()));
                    break;
                case LineBreakInline line:
                    target.Add(line.IsHard ? (Inline)new LineBreak() : new Run(" "));
                    break;
                case CodeInline code:
                    target.Add(new Run(code.Content) { FontFamily = MonoFont, Background = CodeBackground });
                    break;
                case MathInline math:
                    var latex = math.Content.ToString();
                    var visual = RenderMath(latex, 16, TexStyle.Text);
                    target.Add(visual == null
                        ? new Run(InlineMathSource(math, latex)) { FontFamily = MonoFont }
                        : new InlineUIContainer(visual) { BaselineAlignment = BaselineAlignment.Center });
                    break;
                case EmphasisInline emphasis:
                    var span = CreateEmphasis(emphasis);
                    AddInlines(span.Inlines, emphasis);
                    target.Add(span);
                    break;
                case LinkInline link:
                    target.Add(RenderLink(link));
                    break;
                case AutolinkInline autolink:
                    var auto = WebLink(autolink.Url);
                    auto.Inlines.Add(new Run(autolink.Url));
                    target.Add(auto);
                    break;
                case MdContainer nested:
                    AddInlines(target, nested);
                    break;
            }
        }
    }

    private static string InlineMathSource(MathInline math, string latex) => math.Delimiter switch
    {
        '(' => $@"\({latex}\)",
        '[' => $@"\[{latex}\]",
        _ when math.DelimiterCount == 2 => $"$${latex}$$",
        _ => $"${latex}$",
    };

    private static Span CreateEmphasis(EmphasisInline emphasis) => emphasis.DelimiterChar switch
    {
        '~' when emphasis.DelimiterCount == 2 => new Span { TextDecorations = TextDecorations.Strikethrough },
        '~' => new Span { BaselineAlignment = BaselineAlignment.Subscript, FontSize = BaseFontSize * 0.75 },
        '^' => new Span { BaselineAlignment = BaselineAlignment.Superscript, FontSize = BaseFontSize * 0.75 },
        _ when emphasis.DelimiterCount >= 2 => new Bold(),
        _ => new Italic(),
    };

    private Span RenderLink(LinkInline link)
    {
        if (link.IsImage)
        {
            // Never fetch model-supplied image URLs, and do not activate links in the caption.
            var label = new Span { Foreground = MutedBrush, FontStyle = FontStyles.Italic };
            label.Inlines.Add(new Run("["));
            var caption = new System.Text.StringBuilder();
            foreach (var inline in Markdig.Syntax.MarkdownObjectExtensions.Descendants(link))
            {
                if (inline is LiteralInline literal) caption.Append(literal.Content.AsSpan());
                else if (inline is HtmlEntityInline entity) caption.Append(entity.Transcoded.AsSpan());
                else if (inline is CodeInline code) caption.Append(code.Content);
                else if (inline is LineBreakInline) caption.Append(' ');
            }
            label.Inlines.Add(new Run(caption.Length == 0 ? "изображение" : caption.ToString()));
            label.Inlines.Add(new Run("]"));
            return label;
        }

        var span = WebLink(link.Url);
        AddInlines(span.Inlines, link);
        if (span.Inlines.Count == 0)
            span.Inlines.Add(new Run(link.Url ?? string.Empty));
        return span;
    }

    private static Span WebLink(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsWebUri(uri))
            return new Span();

        var hyperlink = new Hyperlink { Foreground = AccentBrush, NavigateUri = uri };
        hyperlink.RequestNavigate += OpenLink;
        return hyperlink;
    }

    private static bool IsWebUri(Uri uri) => uri.IsAbsoluteUri && uri.Host.Length > 0 &&
        uri.Scheme is "https" or "http";

    private static void OpenLink(object sender, RequestNavigateEventArgs args)
    {
        args.Handled = true;
        if (!IsWebUri(args.Uri))
            return;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(args.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // No browser registered for this URL.
        }
    }

    private static Brush Frozen(int rgb, byte alpha = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}
