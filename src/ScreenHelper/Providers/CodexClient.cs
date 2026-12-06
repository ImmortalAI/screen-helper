using System.IO;
using System.Threading.Tasks;

namespace ScreenHelper.Providers;

internal sealed class CodexClient(Settings settings) : IScreenshotProvider
{
    public string Name => "Codex";

    public Task<ProviderResult> AskAsync(string screenshotPath, string prompt)
    {
        var info = CliProcess.CreateStartInfo(settings.CodexExecutable, Path.GetDirectoryName(screenshotPath)!);
        var args = info.ArgumentList;
        args.Add("exec");
        args.Add("--skip-git-repo-check");
        args.Add("--sandbox");
        args.Add("read-only");
        args.Add("--ephemeral");
        args.Add("--image");
        args.Add(Path.GetFileName(screenshotPath));
        args.Add("--");
        args.Add("-");
        return CliProcess.RunAsync(info, Name, prompt, settings.TimeoutSeconds);
    }
}
