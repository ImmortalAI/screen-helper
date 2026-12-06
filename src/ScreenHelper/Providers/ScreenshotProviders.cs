using System;
using System.Threading.Tasks;

namespace ScreenHelper.Providers;

internal interface IScreenshotProvider
{
    string Name { get; }
    Task<ProviderResult> AskAsync(string screenshotPath, string prompt);
}

internal readonly record struct ProviderResult(bool Success, string Text, string? Diagnostics = null);

internal static class ScreenshotProviders
{
    public static IScreenshotProvider Create(Settings settings) => settings.Provider switch
    {
        "claude" => new ClaudeClient(settings),
        "codex" => new CodexClient(settings),
        "omp" => new OmpClient(settings),
        _ => throw new InvalidOperationException(
            $"Неизвестный провайдер '{settings.Provider}'. Укажите 'claude', 'codex' или 'omp' в поле Provider файла config.json."),
    };
}
