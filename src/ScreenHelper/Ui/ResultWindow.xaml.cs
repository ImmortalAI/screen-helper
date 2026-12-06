using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenHelper.Native;

namespace ScreenHelper.Ui;

/// <summary>
/// The answer popup: a topmost, capture-excluded card that first shows a spinner and
/// then the Claude response (or an error). It has no close button — once the answer is
/// shown it auto-dismisses after <see cref="DismissDelay"/>, but the countdown pauses
/// while the mouse is over the card. Draggable by its header.
/// </summary>
public partial class ResultWindow : Window
{
    private static readonly TimeSpan DismissDelay = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _dismissTimer;
    private string _resultText = string.Empty;
    private bool _answered; // true once a result/error is shown (countdown may run)

    public ResultWindow(string providerName)
    {
        InitializeComponent();
        ProviderNameText.Text = providerName;
        LoadingText.Text = $"{providerName} анализирует скриншот…";

        _dismissTimer = new DispatcherTimer { Interval = DismissDelay };
        _dismissTimer.Tick += OnDismissTick;

        SourceInitialized += (_, _) => WindowShield.Apply(this);
        Loaded += OnLoaded;
        Closed += (_, _) => _dismissTimer.Stop();

        // Esc still works as an instant dismiss even without a button.
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        // Pause the auto-dismiss while the pointer is over the popup.
        MouseEnter += (_, _) => _dismissTimer.Stop();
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

    /// <summary>Replaces the spinner with the answer, enables copy, and starts auto-dismiss.</summary>
    public void ShowResult(string text)
    {
        _resultText = text;
        LoadingPanel.Visibility = Visibility.Collapsed;
        ResultText.Text = text;
        ResultText.Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xF2, 0xF8));
        ResultText.Visibility = Visibility.Visible;
        CopyButton.Visibility = Visibility.Visible;
        OnAnswerShown();
    }

    /// <summary>Replaces the spinner with an error message and starts auto-dismiss.</summary>
    public void ShowError(string message)
    {
        _resultText = message;
        LoadingPanel.Visibility = Visibility.Collapsed;
        ResultText.Text = message;
        ResultText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9E, 0x9E));
        ResultText.Visibility = Visibility.Visible;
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
        _dismissTimer.Stop();
        _dismissTimer.Start();
    }

    private void OnDismissTick(object? sender, EventArgs e)
    {
        _dismissTimer.Stop();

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
