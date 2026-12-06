using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ScreenHelper.Native;

namespace ScreenHelper.Providers;

internal static class CliProcess
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static ProcessStartInfo CreateStartInfo(string executable, string workingDirectory) => new()
    {
        FileName = executable,
        WorkingDirectory = workingDirectory,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardInputEncoding = Utf8,
        StandardOutputEncoding = Utf8,
        StandardErrorEncoding = Utf8,
    };

    public static async Task<ProviderResult> RunAsync(
        ProcessStartInfo startInfo, string providerName, string prompt, int timeoutSeconds)
    {
        int seconds = Math.Max(5, timeoutSeconds);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var job = OperatingSystem.IsWindows() ? new ProcessJob() : null;
        if (job != null)
            CliWorker.Wrap(startInfo);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            return new(false, $"Не удалось запустить {providerName} CLI. Проверьте установку и путь к программе.\n\n{ex.Message}");
        }

        using var stdoutReader = process.StandardOutput;
        using var stderrReader = process.StandardError;
        try
        {
            job?.Add(process.SafeHandle);
        }
        catch (Win32Exception ex)
        {
            // No start signal was sent: closing stdin lets the worker exit without running the CLI.
            process.StandardInput.Dispose();
            return new(false, $"Не удалось подготовить запуск {providerName} CLI.\n\n{ex.Message}");
        }

        try
        {
            var stdout = stdoutReader.ReadToEndAsync(timeout.Token);
            var stderr = stderrReader.ReadToEndAsync(timeout.Token);
            var stdin = SendPromptAsync(process.StandardInput, prompt, job != null, timeout.Token);
            // Bound the wait even if a redirected pipe cannot cancel its pending I/O yet.
            await Task.WhenAll(stdout, stderr, stdin, process.WaitForExitAsync(timeout.Token))
                .WaitAsync(timeout.Token).ConfigureAwait(false);

            var output = stdout.Result.Trim();
            int exitCode = process.ExitCode;
            if (exitCode == 0 && output.Length != 0)
                return new(true, output);

            var summary = exitCode == 0
                ? $"Пустой ответ от {providerName}."
                : $"{providerName} CLI завершился с кодом {exitCode}.";
            var detail = stderr.Result.Trim();
            if (detail.Length == 0)
                detail = output;
            return new(false, detail.Length == 0 ? summary : $"{summary}\n\n{detail}");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            var message = $"{providerName} CLI не ответил за {seconds} с.";
            try
            {
                if (job != null)
                    job.Terminate();
                else if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // The process exited before Kill could terminate it.
            }
            catch (Exception ex) when (ex is Win32Exception or AggregateException)
            {
                message += $"\n\nНе удалось завершить процесс: {ex.Message}";
            }
            return new(false, message);
        }
    }

    private static async Task SendPromptAsync(StreamWriter input, string prompt, bool startWorker,
        CancellationToken cancellationToken)
    {
        try
        {
            using (input)
            {
                if (startWorker)
                    await input.WriteAsync(CliWorker.StartSignal).ConfigureAwait(false);
                await input.WriteAsync(prompt.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // A CLI that closes its input early reports the failure through stderr and its exit code.
        }
    }
}
