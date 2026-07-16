using System;
using System.Windows.Interop;

namespace ScreenHelper.Native;

/// <summary>
/// Registers a single system-wide hotkey and raises <see cref="Pressed"/> when it fires.
/// Uses a message-only HWND so no visible window is needed.
/// </summary>
internal sealed class HotKeyManager : IDisposable
{
    private const int HotKeyId = 0x4A11;

    private readonly HwndSource _source;
    private bool _registered;

    public event Action? Pressed;

    public HotKeyManager()
    {
        // A 0x0 message-only-ish window that only exists to receive WM_HOTKEY.
        var parameters = new HwndSourceParameters("ScreenHelper.HotKeyWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    /// <summary>Registers the hotkey. Returns false if the combo is already taken.</summary>
    public bool Register(HotKey hotKey)
    {
        Unregister();
        _registered = NativeMethods.RegisterHotKey(
            _source.Handle, HotKeyId, hotKey.Modifiers, hotKey.VirtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_source.Handle, HotKeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotKeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
