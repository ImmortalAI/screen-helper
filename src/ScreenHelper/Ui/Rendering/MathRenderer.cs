using System;
using System.Windows.Controls;
using System.Windows.Media;
using WpfMath.Parsers;
using WpfMath.Rendering;
using XamlMath;
using XamlMath.Exceptions;

namespace ScreenHelper.Ui.Rendering;

internal static class MathRenderer
{
    public const int MaxFormulaLength = 512;

    public static Image? TryRender(string latex, double scale, Brush foreground, TexStyle style)
    {
        if (latex.Length > MaxFormulaLength || string.IsNullOrWhiteSpace(latex) || !IsWithinParseBudget(latex))
            return null;

        try
        {
            var formula = WpfTeXFormulaParser.Instance.Parse(latex.Trim());
            var environment = WpfTeXEnvironment.Create(style, scale, "Segoe UI", foreground);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                formula.RenderTo(context, environment, scale);
            var bounds = drawing.Bounds;
            if (bounds.IsEmpty || !(bounds.Width is > 0 and <= 16_384 && bounds.Height is > 0 and <= 16_384))
                return null;

            var source = new DrawingImage(drawing);
            source.Freeze();
            return new Image
            {
                Source = source,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                MaxWidth = 416,
            };
        }
        catch (Exception ex) when (ex is TexException or ArgumentException or FormatException or ArithmeticException)
        {
            return null; // Unsupported formula: the caller keeps its source visible.
        }
    }

    private static bool IsWithinParseBudget(string latex)
    {
        // WpfMath parses groups recursively and repeatedly copies rows when appending atoms.
        int depth = 0;
        int commands = 0;
        for (int i = 0; i < latex.Length; i++)
        {
            switch (latex[i])
            {
                case '\\':
                    if (++commands > 64)
                        return false;
                    if (i + 1 < latex.Length && latex[i + 1] is '\\' or '{' or '}')
                        i++;
                    break;
                case '{':
                    if (++depth > 32)
                        return false;
                    break;
                case '}':
                    if (depth > 0)
                        depth--;
                    break;
            }
        }
        return true;
    }
}
