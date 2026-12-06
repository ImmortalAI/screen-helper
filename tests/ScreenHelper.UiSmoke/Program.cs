using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenHelper.Ui;

internal static class Program
{
    private const string Sample = """
        # Ответ со снимка

        **Сумма** $x+y$ и \(a^2+b^2=c^2\), где x &lt; y.

        - Пункт списка

        | Обозначение | Значение |
        | --- | --- |
        | `x` | 2 |

        $$\frac{1}{2}$$

        \[\sqrt{4}=2\]

        \[
        \cancel{x}+y=y
        \]

        [Справка](https://example.com/) · [Только подпись](file:///invalid/path)

        ![Подпись рисунка](https://example.invalid/image.png)

        Литерал: `\(x\) \[y\]`.

        > ````regex
        > \(не формула\)
        > ```
        > \[тоже код\]
        > ````

        <div>Сырой HTML</div>
        """;

    [STAThread]
    public static void Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new ResultWindow("Тестовый ответ", TimeSpan.Zero) { ShowActivated = false };
        window.Show();
        try
        {
            var view = (RichTextBox)window.FindName("ResultView");
            window.ShowResult(Sample);
            window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var document = view.Document;
            string text = ReadText(document);
            var inlines = document.Blocks.OfType<Paragraph>().SelectMany(paragraph => paragraph.Inlines);
            var display = document.Blocks.OfType<BlockUIContainer>().Select(block => block.Child).OfType<Image>().ToArray();
            Require(document.Blocks.OfType<Table>().Single().RowGroups[0].Rows.Count == 2, "A pipe table did not render.");
            Require(document.Blocks.OfType<List>().Single().ListItems.Count == 1, "A Markdown list did not render.");
            Require(inlines.OfType<InlineUIContainer>().Count() == 2, "Both inline math syntaxes must render.");
            Require(display.Length == 3 && display.All(image => image.ActualWidth > 0 && image.ActualWidth <= view.ActualWidth),
                "Both single-line and multiline display formulas must lay out inside the card.");
            Require(HasStroke(((DrawingImage)display[2].Source).Drawing), "The cancellation stroke was lost.");
            Require(inlines.OfType<Hyperlink>().Single().NavigateUri.Scheme == "https" && text.Contains("Только подпись"),
                "Only a web URL may be clickable; an unsafe link must keep its label.");
            Require(text.Contains("x < y") && text.Contains("<div>Сырой HTML</div>") && text.Contains("[Подпись рисунка]"),
                "Entities, raw HTML and an image caption must remain visible as text.");
            Require(text.Contains(@"\(x\) \[y\]") && text.Contains(@"\[тоже код\]"), "LaTeX-like code was rewritten.");
            Require(!ApplicationCommands.Print.CanExecute(null, view), "A HUD command would open a separate print dialog.");
            SavePreview((FrameworkElement)window.Content, args[0]);

            window.ShowResult("До формулы.\n$$x+y$$\nМежду формулами.\n\\[a+b\\]\nПосле формулы.");
            Require(view.Document.Blocks.OfType<BlockUIContainer>().Count() == 2 &&
                ReadText(view.Document).Contains("После формулы."),
                "Standalone display pairs must keep their own blocks even without blank lines.");

            window.ShowResult("\\[\n> \\]\n\n## Заголовок сохранён");
            Require(view.Document.Blocks.OfType<Paragraph>().Any(p => p.FontWeight == FontWeights.SemiBold &&
                new TextRange(p.ContentStart, p.ContentEnd).Text.Contains("Заголовок сохранён")),
                "An unmatched opener must not consume later headings or use a closer in another container.");

            var longFormula = new string('x', 600);
            var deepFormula = new string('{', 40) + "x" + new string('}', 40);
            window.ShowResult($"$$\\notASupportedCommand{{x}}$$\n\n$$\n{longFormula}\n$$\n\n${deepFormula}$\n\nОбычный текст \\[ без закрытия.");
            var fallback = ReadText(view.Document);
            Require(fallback.Contains(@"\notASupportedCommand{x}") && fallback.Contains(longFormula) &&
                fallback.Contains(deepFormula) && fallback.Contains("Обычный текст [ без закрытия."),
                "Malformed, oversized or unmatched math must remain readable.");

            const string error = "**Ошибка** $x$ [не ссылка](https://example.invalid)";
            window.ShowError(error);
            Require(ReadText(view.Document).TrimEnd() == error, "An error was interpreted as markup.");
            Console.WriteLine("WPF card: Markdown, LaTeX, literal forms, inert links, error fallback and preview passed.");
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }
    }

    private static string ReadText(FlowDocument document) => new TextRange(document.ContentStart, document.ContentEnd).Text;

    private static bool HasStroke(Drawing drawing) => drawing is GeometryDrawing { Pen: not null } ||
        drawing is DrawingGroup group && group.Children.Any(HasStroke);

    private static void SavePreview(FrameworkElement card, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(card.ActualWidth), (int)Math.Ceiling(card.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(card);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        png.Save(output);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
