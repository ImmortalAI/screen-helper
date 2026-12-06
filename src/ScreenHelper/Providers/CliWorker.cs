using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace ScreenHelper.Providers;

internal static class CliWorker
{
    private const string Flag = "--screen-helper-cli-worker";
    public const char StartSignal = '\u0001';

    public static void Wrap(ProcessStartInfo info)
    {
        var args = info.ArgumentList;
        args.Insert(0, info.FileName);
        args.Insert(0, Flag);

        string host = Environment.ProcessPath!;
        if (string.Equals(Path.GetFileNameWithoutExtension(host), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string entry = Environment.GetCommandLineArgs()[0];
            if (string.Equals(Path.GetExtension(entry), ".dll", StringComparison.OrdinalIgnoreCase))
                args.Insert(0, Path.GetFullPath(entry));
        }

        info.FileName = host;
    }

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0 || args[0] != Flag)
            return false;

        exitCode = RunAsync(args).GetAwaiter().GetResult();
        return true;
    }

    private static async Task<int> RunAsync(string[] args)
    {
        using var input = Console.OpenStandardInput();
        // Never start the provider until the parent confirms we belong to its job.
        if (args.Length < 2 || input.ReadByte() != StartSignal)
            return 1;

        using var error = Console.OpenStandardError();
        try
        {
            var info = CliProcess.CreateStartInfo(args[1], Environment.CurrentDirectory);
            for (int i = 2; i < args.Length; i++)
                info.ArgumentList.Add(args[i]);

            using var process = new Process { StartInfo = info };
            process.Start();
            using var stdout = process.StandardOutput;
            using var stderr = process.StandardError;
            using var output = Console.OpenStandardOutput();
            await Task.WhenAll(
                ForwardInputAsync(input, process.StandardInput),
                stdout.BaseStream.CopyToAsync(output),
                stderr.BaseStream.CopyToAsync(error),
                process.WaitForExitAsync()).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            await error.WriteAsync(Encoding.UTF8.GetBytes($"Не удалось выполнить CLI: {ex.Message}\n"))
                .ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task ForwardInputAsync(Stream source, StreamWriter target)
    {
        try
        {
            using (target)
                await source.CopyToAsync(target.BaseStream).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // A provider can close stdin early when reporting an error.
        }
    }
}
