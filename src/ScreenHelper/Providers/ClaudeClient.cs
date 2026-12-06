using System;
using System.IO;
using System.Threading.Tasks;

namespace ScreenHelper.Providers;

internal sealed class ClaudeClient(Settings settings) : IScreenshotProvider
{
    public string Name => "Claude";

    public Task<ProviderResult> AskAsync(string screenshotPath, string prompt)
    {
        bool windows = OperatingSystem.IsWindows();
        var info = CliProcess.CreateStartInfo(
            windows ? "cmd.exe" : settings.ClaudeExecutable, Path.GetDirectoryName(screenshotPath)!);
        var args = info.ArgumentList;
        if (windows)
        {
            // npm installs Claude as a .cmd shim on Windows.
            args.Add("/c");
            args.Add(settings.ClaudeExecutable);
        }

        args.Add("-p");
        foreach (var arg in settings.ClaudeExtraArgs)
            args.Add(arg);

        return CliProcess.RunAsync(info, Name, prompt, settings.TimeoutSeconds);
    }
}
