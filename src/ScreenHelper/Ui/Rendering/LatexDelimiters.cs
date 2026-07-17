using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenHelper.Ui.Rendering;

/// <summary>
/// Markdig's math extension only understands <c>$...$</c> and <c>$$...$$</c>, but models
/// routinely emit the <c>\(...\)</c> / <c>\[...\]</c> forms. This rewrites the latter into
/// the former before parsing.
/// </summary>
internal static class LatexDelimiters
{
    // Negative lookbehind so an escaped backslash is left alone: inside math, "\\[2pt]" is a
    // line break with spacing, not an opening display delimiter.
    private static readonly Regex DisplayOpen = new(@"(?<!\\)\\\[", RegexOptions.Compiled);
    private static readonly Regex DisplayClose = new(@"(?<!\\)\\\]", RegexOptions.Compiled);
    private static readonly Regex InlineOpen = new(@"(?<!\\)\\\(", RegexOptions.Compiled);
    private static readonly Regex InlineClose = new(@"(?<!\\)\\\)", RegexOptions.Compiled);

    public static string Normalize(string markdown)
    {
        // Nothing to rewrite without a backslash; skip the whole pass.
        if (string.IsNullOrEmpty(markdown) || !markdown.Contains('\\'))
            return markdown;

        var result = new StringBuilder(markdown.Length);
        bool insideFence = false;
        var lines = markdown.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) ||
                trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                insideFence = !insideFence;
            }

            // Code fences are verbatim — never rewrite their contents.
            result.Append(insideFence ? line : Convert(line));
            if (i < lines.Length - 1)
                result.Append('\n');
        }

        return result.ToString();
    }

    private static string Convert(string line)
    {
        line = DisplayOpen.Replace(line, "$$");
        line = DisplayClose.Replace(line, "$$");
        line = InlineOpen.Replace(line, "$");
        line = InlineClose.Replace(line, "$");
        return line;
    }
}
