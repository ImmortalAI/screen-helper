using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenHelper;

/// <summary>
/// User-editable configuration, persisted to
/// <c>%APPDATA%\ScreenHelper\config.json</c>. Every field has a sensible default,
/// so a missing or partial file still works.
/// </summary>
public sealed class Settings
{
    /// <summary>Global hotkey, e.g. "Ctrl+Shift+Space". Modifiers: Ctrl, Shift, Alt, Win.</summary>
    public string Hotkey { get; set; } = "Ctrl+Shift+Space";

    /// <summary>Executable to launch. Usually just "claude" (resolved via PATH).</summary>
    public string ClaudeExecutable { get; set; } = "claude";

    /// <summary>
    /// Extra CLI args. "-p" (print mode) and the prompt (sent via stdin) are added
    /// automatically. Read must be allowed so Claude can open the screenshot.
    /// </summary>
    public List<string> ClaudeExtraArgs { get; set; } = new() { "--allowed-tools", "Read" };

    /// <summary>
    /// Prompt sent to Claude. <c>{FILE}</c> is replaced with the screenshot filename.
    /// The screenshot lives in the process working directory, so a bare filename is enough.
    /// </summary>
    public string PromptTemplate { get; set; } =
        "На изображении {FILE} — скриншот всего экрана. Прочитай этот файл ({FILE}) " +
        "и кратко помоги: объясни, что на экране, или ответь на вопрос/реши задачу, которая на нём видна. " +
        "Отвечай на русском, по делу, без вводных фраз. " +
        "Оформляй ответ в Markdown (списки, **жирный**, `код`, таблицы). Заголовки не используй. " +
        "Математику пиши в LaTeX: $...$ внутри строки и $$...$$ для отдельных формул.";

    /// <summary>Max seconds to wait for the Claude CLI before giving up.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// How long the answer popup stays visible after the response arrives, in seconds.
    /// The countdown pauses while the mouse is over the card. Set to 0 (or less) to keep
    /// the popup open until it is dismissed with Esc.
    /// </summary>
    public double AutoHideSeconds { get; set; } = 5;

    [JsonIgnore]
    public static string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenHelper");

    [JsonIgnore]
    public static string ConfigPath => Path.Combine(ConfigDirectory, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var loaded = JsonSerializer.Deserialize<Settings>(json, JsonOptions);
                if (loaded != null)
                    return loaded;
            }
        }
        catch
        {
            // Fall back to defaults on any parse/IO error.
        }

        var defaults = new Settings();
        defaults.Save(); // Materialize a template the user can edit.
        return defaults;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Non-fatal: running with in-memory defaults is fine.
        }
    }
}
