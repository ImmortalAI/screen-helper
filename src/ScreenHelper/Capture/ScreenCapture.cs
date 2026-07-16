using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;
using ScreenHelper.Native;
using Int32Rect = System.Windows.Int32Rect;

namespace ScreenHelper.Capture;

/// <summary>Captures the whole virtual desktop and crops sub-regions from it.</summary>
internal static class ScreenCapture
{
    /// <summary>Origin of the virtual screen in physical pixels (can be negative).</summary>
    public static (int X, int Y, int Width, int Height) VirtualScreen()
    {
        int x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int w = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int h = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        if (w <= 0) w = 1;
        if (h <= 0) h = 1;
        return (x, y, w, h);
    }

    /// <summary>
    /// Grabs the entire virtual desktop into a bitmap. Call this <b>before</b> any
    /// overlay is shown so the freeze-frame is clean. The process is DPI-aware, so
    /// this is a full-resolution physical-pixel capture.
    /// </summary>
    public static Bitmap CaptureVirtualScreen()
    {
        var (x, y, w, h) = VirtualScreen();
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }
        return bmp;
    }

    /// <summary>Converts a GDI+ bitmap into a frozen WPF image source for display.</summary>
    public static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var source = BitmapSource.Create(
                bitmap.Width, bitmap.Height,
                96, 96, // logical DPI of the source buffer; the window stretches it to fit
                System.Windows.Media.PixelFormats.Bgra32, null,
                data.Scan0, data.Stride * bitmap.Height, data.Stride);
            source.Freeze(); // usable across threads, and immutable
            return source;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>
    /// Crops <paramref name="pixelRegion"/> (in bitmap pixel coordinates, i.e. relative
    /// to the virtual-screen origin) and writes it to <paramref name="path"/> as PNG.
    /// </summary>
    public static void CropToPng(Bitmap source, Int32Rect pixelRegion, string path)
    {
        var rect = ClampToBitmap(pixelRegion, source.Width, source.Height);
        using var crop = source.Clone(rect, source.PixelFormat);

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        crop.Save(path, ImageFormat.Png);
    }

    private static Rectangle ClampToBitmap(Int32Rect region, int width, int height)
    {
        int left = Math.Max(0, region.X);
        int top = Math.Max(0, region.Y);
        int right = Math.Min(width, region.X + region.Width);
        int bottom = Math.Min(height, region.Y + region.Height);

        int w = Math.Max(1, right - left);
        int h = Math.Max(1, bottom - top);
        return new Rectangle(left, top, w, h);
    }
}
