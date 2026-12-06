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

    /// <summary>Screenshot provider: "claude" (default), "codex", or "omp".</summary>
    public string Provider { get; set; } = "claude";

    /// <summary>Executable to launch. Usually just "claude" (resolved via PATH).</summary>
    public string ClaudeExecutable { get; set; } = "claude";

    /// <summary>
    /// Extra CLI args. "-p" (print mode) and the prompt (sent via stdin) are added
    /// automatically. Read must be allowed so Claude can open the screenshot.
    /// </summary>
    public List<string> ClaudeExtraArgs { get; set; } = new() { "--allowed-tools", "Read" };

    /// <summary>Native Codex executable, usually "codex" (resolved via PATH).</summary>
    public string CodexExecutable { get; set; } = "codex";

    /// <summary>Native Oh My Pi executable, usually "omp" (resolved via PATH).</summary>
    public string OmpExecutable { get; set; } = "omp";

    /// <summary>OMP vision model as provider/id; null lets OMP choose the initial model.</summary>
    public string? OmpModel { get; set; }

    /// <summary>Optional outbound proxy environment overrides for Codex.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string?>? CodexProxy { get; set; }

    /// <summary>Optional outbound proxy environment overrides for OMP.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string?>? OmpProxy { get; set; }

    /// <summary>
    /// Prompt sent to the selected CLI. <c>{FILE}</c> is replaced with the screenshot filename.
    /// The screenshot lives in the process working directory, so a bare filename is enough.
    /// </summary>
    public string PromptTemplate { get; set; } =
        "На изображении {FILE} — скриншот всего экрана. Прочитай этот файл ({FILE}) " +
        "и кратко помоги: объясни, что на экране, или ответь на вопрос/реши задачу, которая на нём видна. " +
        "Отвечай на русском, по делу, без вводных фраз. " +
        "Оформляй ответ в Markdown: списки, **жирный**, `код`, таблицы. Заголовки не используй. " +
        "Математику пиши в LaTeX: $...$ внутри строки и $$...$$ для отдельных формул.";

    /// <summary>Max seconds to wait for the CLI before giving up.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Seconds before the answer auto-hides; zero or less disables the timer.</summary>
    public double AutoHideSeconds { get; set; } = 5;

    [JsonIgnore]
    internal TimeSpan ResultDismissDelay
    {
        get
        {
            double seconds = double.IsFinite(AutoHideSeconds) ? AutoHideSeconds : 5;
            return seconds <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Clamp(seconds, 0.001, 3600));
        }
    }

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
            var json = File.ReadAllText(ConfigPath);
            return JsonSerializer.Deserialize<Settings>(json, JsonOptions)
                ?? throw new JsonException($"Ожидался объект настроек в '{ConfigPath}'.");
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // First launch: no saved provider choice.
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
