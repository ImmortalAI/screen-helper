using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfMath.Parsers;
using WpfMath.Rendering;
using XamlMath;

namespace ScreenHelper.Ui.Rendering;

/// <summary>
/// Renders a LaTeX formula into a WPF element using WpfMath.
///
/// We go through <c>RenderToGeometry</c> rather than the ready-made <c>FormulaControl</c>
/// on purpose: a <see cref="Geometry"/> carries no colour, so we can fill it with the
/// card's foreground brush and get light formulae on our dark background. It also stays
/// pure WPF — no child HWND — so the window's capture-exclusion still applies.
/// </summary>
internal static class MathRenderer
{
    /// <summary>
    /// Builds a visual for <paramref name="latex"/>, or null if it can't be parsed
    /// (caller is expected to fall back to showing the raw source).
    /// </summary>
    public static FrameworkElement? TryRender(string latex, double scale, Brush foreground, TexStyle style)
    {
        if (string.IsNullOrWhiteSpace(latex))
            return null;

        try
        {
            var formula = WpfTeXFormulaParser.Instance.Parse(latex.Trim());
            var environment = WpfTeXEnvironment.Create(style, scale, "Segoe UI", foreground);
            var geometry = formula.RenderToGeometry(environment, scale);

            var drawing = new GeometryDrawing(foreground, null, geometry);
            var source = new DrawingImage(drawing);
            source.Freeze();

            return new Image { Source = source, Stretch = Stretch.None };
        }
        catch (Exception)
        {
            // An LLM emits unsupported or malformed LaTeX often enough that a parse
            // failure must never take down the popup. The caller shows the raw source.
            return null;
        }
    }
}
