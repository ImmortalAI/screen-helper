using System;
using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;

namespace ScreenHelper.Ui.Rendering;

internal static class LatexDelimiters
{
    public static MarkdownPipelineBuilder UseLatexDelimiters(this MarkdownPipelineBuilder pipeline)
    {
        // Escape processing normally consumes a backslash before punctuation. Code and
        // link destinations are still parsed by Markdig in their own contexts.
        pipeline.InlineParsers.Insert(0, new BracketInlineParser());
        pipeline.BlockParsers.Insert(0, new DisplayBlockParser());
        return pipeline;
    }

    private static int FindClosing(ReadOnlySpan<char> text, char closing)
    {
        for (int i = 2; i + 1 < text.Length && text[i] is not ('\r' or '\n'); i++)
        {
            if (text[i] == '\\')
            {
                if (closing != '$' && text[i + 1] == closing)
                    return i;
                i++; // An escaped backslash cannot also start a closing delimiter.
            }
            else if (closing == '$' && text[i] == '$' && text[i + 1] == '$')
                return i;
        }
        return -1;
    }

    private sealed class BracketInlineParser : InlineParser
    {
        public BracketInlineParser() => OpeningCharacters = ['\\'];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            char opening = slice.PeekChar();
            if (opening is not ('(' or '['))
                return false;

            int end = FindClosing(slice.AsSpan(), opening == '(' ? ')' : ']');
            if (end <= 2)
                return false;

            int start = slice.Start;
            processor.Inline = new MathInline
            {
                Content = new StringSlice(slice.Text, start + 2, start + end - 1),
                Delimiter = opening,
                DelimiterCount = opening == '[' ? 2 : 1,
                Span = new SourceSpan(processor.GetSourcePosition(start, out int line, out int column),
                    processor.GetSourcePosition(start + end + 1)),
                Line = line,
                Column = column,
            };
            slice.Start += end + 2;
            return true;
        }
    }

    private sealed class DisplayBlockParser : BlockParser
    {
        public DisplayBlockParser() => OpeningCharacters = ['\\', '$'];

        public override BlockState TryOpen(BlockProcessor processor)
        {
            if (processor.IsCodeIndent)
                return BlockState.None;

            var line = processor.Line;
            var text = line.AsSpan().TrimEnd();
            bool brackets = text.StartsWith(@"\[", StringComparison.Ordinal);
            if (!brackets && !text.StartsWith("$$", StringComparison.Ordinal))
                return BlockState.None;

            int end = FindClosing(text, brackets ? ']' : '$');
            bool completeLine = end > 2 && end == text.Length - 2 && !text[2..end].Trim().IsEmpty;
            if (!completeLine && !(brackets && text.Length == 2 && HasClosingLine(processor)))
                return BlockState.None; // Markdig owns multiline dollar fences.

            var math = new MathBlock(this)
            {
                Column = processor.Column,
                Span = new SourceSpan(processor.Start, line.End),
                FencedChar = brackets ? '[' : '$',
                OpeningFencedCharCount = 2,
            };
            processor.NewBlocks.Push(math);
            if (!completeLine)
                return BlockState.ContinueDiscard;

            var body = new StringSlice(line.Text, line.Start + 2, line.Start + end - 1);
            math.AppendLine(ref body, processor.Column + 2, processor.LineIndex,
                processor.CurrentLineStartPosition, processor.TrackTrivia);
            math.ClosingFencedCharCount = 2;
            return BlockState.BreakDiscard;
        }

        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (!IsClosingLine(processor.Line.AsSpan()))
                return BlockState.Continue;

            var math = (MathBlock)block;
            math.ClosingFencedCharCount = 2;
            math.Span.End = processor.Line.End;
            return BlockState.BreakDiscard;
        }

        private static bool IsClosingLine(ReadOnlySpan<char> line) => line.Trim().SequenceEqual(@"\]");

        private static bool HasClosingLine(BlockProcessor processor)
        {
            int quoteDepth = 0;
            bool inList = false;
            for (Block? parent = processor.GetCurrentContainerOpened(); parent != null; parent = parent.Parent)
            {
                if (parent is QuoteBlock)
                    quoteDepth++;
                inList |= parent is ListItemBlock;
            }

            // Look ahead through the opener's container prefixes only. In particular a
            // quoted \] cannot pair with an opener in ordinary prose.
            int listColumn = inList ? processor.ColumnBeforeIndent : 0;
            var source = processor.Line.Text.AsSpan(processor.Line.End + 1);
            if (source.StartsWith("\r\n", StringComparison.Ordinal))
                source = source[2..];
            else if (!source.IsEmpty && source[0] is '\r' or '\n')
                source = source[1..];
            foreach (var line in source.EnumerateLines())
            {
                int offset = 0, column = 0, quotes = 0;
                while (offset < line.Length)
                {
                    char c = line[offset];
                    if (c == ' ')
                        column++;
                    else if (c == '\t')
                        column += 4 - column % 4;
                    else if (c == '>' && quotes < quoteDepth)
                    {
                        quotes++;
                        column++;
                    }
                    else
                        break;
                    offset++;
                }

                var content = line[offset..];
                if (quotes < quoteDepth || column < listColumn && !content.IsEmpty)
                    return false;
                if (IsClosingLine(content))
                    return true;
                if (content.TrimEnd().SequenceEqual(@"\["))
                    return false;
            }
            return false;
        }
    }
}
