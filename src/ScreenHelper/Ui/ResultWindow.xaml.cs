using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using ScreenHelper.Native;
using ScreenHelper.Ui.Rendering;

namespace ScreenHelper.Ui;

/// <summary>
/// The answer popup: a topmost, capture-excluded card that first shows a spinner and
/// then the Claude response (or an error). It has no close button — once the answer is
/// shown it auto-dismisses after the configured delay, but the countdown pauses while
/// the mouse is over the card. A non-positive delay disables auto-dismiss (Esc only).
/// Draggable by its header.
/// </summary>
public partial class ResultWindow : Window
{
    private readonly DispatcherTimer? _dismissTimer; // null when auto-dismiss is disabled
    private string _resultText = string.Empty;
    private bool _answered; // true once a result/error is shown (countdown may run)

    /// <param name="dismissDelay">
    /// How long to keep the popup after the answer appears. Zero or negative keeps it open
    /// until dismissed with Esc.
    /// </param>
    public ResultWindow(TimeSpan dismissDelay)
    {
        InitializeComponent();

        if (dismissDelay > TimeSpan.Zero)
        {
            _dismissTimer = new DispatcherTimer { Interval = dismissDelay };
            _dismissTimer.Tick += OnDismissTick;
        }

        SourceInitialized += (_, _) => WindowShield.Apply(this);
        Loaded += OnLoaded;
        Closed += (_, _) => _dismissTimer?.Stop();

        // Esc still works as an instant dismiss even without a button.
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        // Pause the auto-dismiss while the pointer is over the popup.
        MouseEnter += (_, _) => _dismissTimer?.Stop();
        MouseLeave += (_, _) => { if (_answered) RestartDismissCountdown(); };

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

    /// <summary>Replaces the spinner with the rendered answer and starts auto-dismiss.</summary>
    public void ShowResult(string text)
    {
        // Keep the raw Markdown for Copy — that's what a user pasting elsewhere wants.
        _resultText = text;
        ShowDocument(MarkdownFlowRenderer.Render(text));
    }

    /// <summary>Replaces the spinner with an error message and starts auto-dismiss.</summary>
    public void ShowError(string message)
    {
        _resultText = message;
        ShowDocument(MarkdownFlowRenderer.RenderError(message));
    }

    private void ShowDocument(FlowDocument document)
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        ResultView.Document = document;
        ResultView.Visibility = Visibility.Visible;
        CopyButton.Visibility = Visibility.Visible;
        OnAnswerShown();
    }

    private void OnAnswerShown()
    {
        _answered = true;
        RepositionAfterResize();

        // Don't start vanishing if the user is already reading (hovering) the card.
        if (!IsMouseOver)
            RestartDismissCountdown();
    }

    private void RestartDismissCountdown()
    {
        if (_dismissTimer == null)
            return; // auto-dismiss disabled

        _dismissTimer.Stop();
        _dismissTimer.Start();
    }

    private void OnDismissTick(object? sender, EventArgs e)
    {
        _dismissTimer?.Stop();

        // Safety net: if the pointer slipped back over the card, keep it open.
        if (IsMouseOver)
        {
            RestartDismissCountdown();
            return;
        }

        Close();
    }

    private void RepositionAfterResize()
    {
        // Content grew; keep the card pinned to the bottom-right corner.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 8;
            Top = work.Bottom - ActualHeight - 8;
        }), DispatcherPriority.Loaded);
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
}
