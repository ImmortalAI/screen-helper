using System;
using System.Windows;
using System.Windows.Interop;

namespace ScreenHelper.Native;

/// <summary>
/// Applies the two properties that make our overlays behave like a HUD:
/// excluded from screen capture/recording, and hidden from Alt+Tab / taskbar.
/// </summary>
internal static class WindowShield
{
    /// <summary>
    /// Excludes the window from screen capture and video recording. Prefers
    /// WDA_EXCLUDEFROMCAPTURE (window still visible on screen, blank in captures);
    /// falls back to WDA_MONITOR on very old Windows 10 builds.
    /// Must be called after the HWND exists (e.g. in SourceInitialized).
    /// </summary>
    public static void ExcludeFromCapture(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        if (!NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE))
        {
            // Older builds: WDA_MONITOR also blanks the window in captures.
            NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_MONITOR);
        }
    }

    /// <summary>Hides the window from the Alt+Tab switcher and the taskbar.</summary>
    public static void HideFromSwitcher(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        ex |= NativeMethods.WS_EX_TOOLWINDOW;
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, ex);
    }

    /// <summary>Convenience: apply both shields. Call from SourceInitialized.</summary>
    public static void Apply(Window window)
    {
        ExcludeFromCapture(window);
        HideFromSwitcher(window);
    }
}
