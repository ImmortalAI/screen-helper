using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ScreenHelper.Native;

namespace ScreenHelper.Ui;

/// <summary>
/// The answer popup: a topmost, capture-excluded card that first shows a spinner and
/// then the Claude response (or an error). Draggable by its header; Esc closes it.
/// </summary>
public partial class ResultWindow : Window
{
    private string _resultText = string.Empty;

    public ResultWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) => WindowShield.Apply(this);
        Loaded += OnLoaded;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Bottom-right of the primary work area (DIP), with a small margin.
        var work = SystemParameters.WorkArea;
        Left = work.Right - ActualWidth - 8;
        Top = work.Bottom - ActualHeight - 8;
    }

    /// <summary>Replaces the spinner with the answer and enables copy.</summary>
    public void ShowResult(string text)
    {
        _resultText = text;
        LoadingPanel.Visibility = Visibility.Collapsed;
        ResultText.Text = text;
        ResultText.Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xF2, 0xF8));
        ResultText.Visibility = Visibility.Visible;
        CopyButton.Visibility = Visibility.Visible;
        RepositionAfterResize();
    }

    /// <summary>Replaces the spinner with an error message.</summary>
    public void ShowError(string message)
    {
        _resultText = message;
        LoadingPanel.Visibility = Visibility.Collapsed;
        ResultText.Text = message;
        ResultText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9E, 0x9E));
        ResultText.Visibility = Visibility.Visible;
        CopyButton.Visibility = Visibility.Visible;
        RepositionAfterResize();
    }

    private void RepositionAfterResize()
    {
        // Content grew; keep the card pinned to the bottom-right corner.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 8;
            Top = work.Bottom - ActualHeight - 8;
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(_resultText))
                Clipboard.SetText(_resultText);
        }
        catch
        {
            // Clipboard can transiently fail; ignore.
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
