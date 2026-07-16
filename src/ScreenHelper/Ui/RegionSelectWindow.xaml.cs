using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenHelper.Native;

namespace ScreenHelper.Ui;

/// <summary>
/// Full-virtual-desktop overlay that shows a frozen screenshot and lets the user
/// rubber-band a rectangle. The window is excluded from capture, so it never shows
/// up in a recording. The selected region is returned in <see cref="SelectedPixelRegion"/>
/// in bitmap-pixel coordinates (relative to the virtual-screen origin).
/// </summary>
public partial class RegionSelectWindow : Window
{
    private readonly BitmapSource _frozen;
    private Point _startDip;
    private bool _dragging;

    /// <summary>The chosen region in pixels, or null if cancelled. Valid only when DialogResult == true.</summary>
    public Int32Rect? SelectedPixelRegion { get; private set; }

    public RegionSelectWindow(BitmapSource frozen)
    {
        InitializeComponent();
        _frozen = frozen;
        FrozenImage.Source = frozen;
        BrightImage.Source = frozen;

        // Cover the whole virtual desktop. Coordinates are DIP; WPF maps them per-monitor.
        // (Pixel-accurate cropping is handled separately via the frozen bitmap size.)
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        SourceInitialized += (_, _) => WindowShield.Apply(this);
        Loaded += (_, _) => { Activate(); Focus(); };

        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonUp += (_, _) => Cancel();
        KeyDown += OnKeyDown;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Cancel();
    }

    private void Cancel()
    {
        SelectedPixelRegion = null;
        DialogResult = false;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _startDip = e.GetPosition(Root);
        Hint.Visibility = Visibility.Collapsed;
        SelectionRect.Visibility = Visibility.Visible;
        BrightImage.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
        Root.CaptureMouse();
        UpdateSelection(_startDip);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging)
            UpdateSelection(e.GetPosition(Root));
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;

        _dragging = false;
        Root.ReleaseMouseCapture();
        var end = e.GetPosition(Root);

        var dip = MakeRect(_startDip, end);
        var pixels = DipToPixels(dip);

        // Ignore accidental clicks / tiny drags.
        if (pixels.Width < 4 || pixels.Height < 4)
        {
            Cancel();
            return;
        }

        SelectedPixelRegion = pixels;
        DialogResult = true;
    }

    private void UpdateSelection(Point current)
    {
        var r = MakeRect(_startDip, current);

        Canvas.SetLeft(SelectionRect, r.X);
        Canvas.SetTop(SelectionRect, r.Y);
        SelectionRect.Width = r.Width;
        SelectionRect.Height = r.Height;

        // Reveal the selected region at full brightness.
        BrightImage.Clip = new RectangleGeometry(r);

        // Size badge (in physical pixels), placed just above/below the selection.
        var px = DipToPixels(r);
        SizeText.Text = $"{px.Width} × {px.Height}";
        double badgeTop = r.Y - 26 < 0 ? r.Y + 6 : r.Y - 26;
        Canvas.SetLeft(SizeBadge, r.X);
        Canvas.SetTop(SizeBadge, badgeTop);
    }

    private static Rect MakeRect(Point a, Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double w = Math.Abs(a.X - b.X);
        double h = Math.Abs(a.Y - b.Y);
        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// Maps a DIP rectangle on the stretched overlay to pixels in the frozen bitmap.
    /// Because the frozen image fills the overlay exactly (Stretch=Fill), the mapping is
    /// a simple ratio — this keeps "what you selected" and "what gets cropped" in sync
    /// regardless of DPI.
    /// </summary>
    private Int32Rect DipToPixels(Rect dip)
    {
        double scaleX = _frozen.PixelWidth / Math.Max(1.0, Root.ActualWidth);
        double scaleY = _frozen.PixelHeight / Math.Max(1.0, Root.ActualHeight);

        int x = (int)Math.Round(dip.X * scaleX);
        int y = (int)Math.Round(dip.Y * scaleY);
        int w = (int)Math.Round(dip.Width * scaleX);
        int h = (int)Math.Round(dip.Height * scaleY);
        return new Int32Rect(x, y, Math.Max(0, w), Math.Max(0, h));
    }
}
