using System;
using System.Collections.Generic;
using System.Windows.Forms; // System.Windows.Forms.Keys for name -> VK mapping

namespace ScreenHelper.Native;

/// <summary>A parsed hotkey: a set of modifier flags plus a virtual key code.</summary>
internal readonly struct HotKey
{
    public uint Modifiers { get; }
    public uint VirtualKey { get; }
    public string Display { get; }

    private HotKey(uint modifiers, uint virtualKey, string display)
    {
        Modifiers = modifiers;
        VirtualKey = virtualKey;
        Display = display;
    }

    /// <summary>
    /// Parses strings like "Ctrl+Shift+Space", "Alt+F1", "Win+S".
    /// Throws <see cref="FormatException"/> if no non-modifier key is present.
    /// </summary>
    public static HotKey Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("Hotkey is empty.");

        uint mods = 0;
        uint vk = 0;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var display = new List<string>();

        foreach (var raw in parts)
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    mods |= NativeMethods.MOD_CONTROL;
                    display.Add("Ctrl");
                    break;
                case "shift":
                    mods |= NativeMethods.MOD_SHIFT;
                    display.Add("Shift");
                    break;
                case "alt":
                    mods |= NativeMethods.MOD_ALT;
                    display.Add("Alt");
                    break;
                case "win":
                case "windows":
                case "super":
                    mods |= NativeMethods.MOD_WIN;
                    display.Add("Win");
                    break;
                default:
                    vk = ParseKey(raw);
                    display.Add(NormalizeKeyName(raw));
                    break;
            }
        }

        if (vk == 0)
            throw new FormatException($"Hotkey '{text}' has no main key.");

        // MOD_NOREPEAT avoids a flood of events while the key is held.
        return new HotKey(mods | NativeMethods.MOD_NOREPEAT, vk, string.Join("+", display));
    }

    private static uint ParseKey(string name)
    {
        // Accept "Space", "F1", single letters/digits, etc. via the WinForms Keys enum.
        var normalized = name.Length == 1 && char.IsLetterOrDigit(name[0])
            ? (char.IsDigit(name[0]) ? "D" + name : name.ToUpperInvariant())
            : name;

        if (Enum.TryParse<Keys>(normalized, ignoreCase: true, out var key))
            return (uint)key;

        throw new FormatException($"Unknown key '{name}'.");
    }

    private static string NormalizeKeyName(string name) =>
        name.Length == 1 ? name.ToUpperInvariant() : char.ToUpperInvariant(name[0]) + name.Substring(1);
}
