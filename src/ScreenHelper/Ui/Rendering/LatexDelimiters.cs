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
        pipeline.BlockParsers.Insert(0, new BracketBlockParser());
        return pipeline;
    }

    private sealed class BracketInlineParser : InlineParser
    {
        public BracketInlineParser() => OpeningCharacters = ['\\'];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            char opening = slice.PeekChar();
            if (opening is not ('(' or '['))
                return false;

            char closing = opening == '(' ? ')' : ']';
            var text = slice.AsSpan();
            for (int i = 2; i + 1 < text.Length && text[i] is not ('\r' or '\n'); i++)
            {
                if (text[i] != '\\')
                    continue;
                if (text[i + 1] == closing && i > 2)
                {
                    int start = slice.Start;
                    processor.Inline = new MathInline
                    {
                        Content = new StringSlice(slice.Text, start + 2, start + i - 1),
                        Delimiter = opening,
                        DelimiterCount = opening == '[' ? 2 : 1,
                        Span = new SourceSpan(processor.GetSourcePosition(start, out int line, out int column),
                            processor.GetSourcePosition(start + i + 1)),
                        Line = line,
                        Column = column,
                    };
                    slice.Start += i + 2;
                    return true;
                }
                i++; // An escaped backslash cannot also start a closing delimiter.
            }
            return false;
        }
    }

    private sealed class BracketBlockParser : BlockParser
    {
        public BracketBlockParser() => OpeningCharacters = ['\\'];

        public override BlockState TryOpen(BlockProcessor processor)
        {
            var line = processor.Line;
            if (processor.IsCodeIndent || !line.AsSpan().TrimEnd().SequenceEqual(@"\[") ||
                !HasClosingLine(line.Text.AsSpan(line.End + 1)))
                return BlockState.None;

            processor.NewBlocks.Push(new MathBlock(this)
            {
                Column = processor.Column,
                Span = new SourceSpan(processor.Start, line.End),
                FencedChar = '[',
                OpeningFencedCharCount = 2,
            });
            return BlockState.ContinueDiscard;
        }

        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (!processor.Line.AsSpan().Trim().SequenceEqual(@"\]"))
                return BlockState.Continue;

            var math = (MathBlock)block;
            math.ClosingFencedCharCount = 2;
            math.Span.End = processor.Line.End;
            return BlockState.BreakDiscard;
        }

        private static bool HasClosingLine(ReadOnlySpan<char> remaining)
        {
            foreach (var line in remaining.EnumerateLines())
            {
                var content = line.Trim();
                // The processor will enforce the actual container boundaries.
                while (!content.IsEmpty && content[0] == '>')
                    content = content[1..].TrimStart();
                if (content.SequenceEqual(@"\]"))
                    return true;
                if (content.SequenceEqual(@"\["))
                    return false;
            }
            return false;
        }
    }
}
