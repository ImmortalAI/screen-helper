using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ScreenHelper.Native;

namespace ScreenHelper.Capture;

/// <summary>Captures the whole virtual desktop and saves it to disk.</summary>
internal static class ScreenCapture
{
    /// <summary>Origin/size of the virtual screen in physical pixels (origin can be negative).</summary>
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
    /// Grabs the entire virtual desktop (all monitors) into a bitmap. Call this while our
    /// own overlays are hidden so the shot is clean. The process is DPI-aware, so this is a
    /// full-resolution physical-pixel capture.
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

    /// <summary>Writes the bitmap to <paramref name="path"/> as PNG, creating the folder if needed.</summary>
    public static void SavePng(Bitmap bitmap, string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        bitmap.Save(path, ImageFormat.Png);
    }
}
