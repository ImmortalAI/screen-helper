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

    public static int EffectiveTimeout(int timeoutSeconds) => Math.Max(5, timeoutSeconds);

    public static string TimeoutMessage(string providerName, int seconds) =>
        $"{providerName} CLI не ответил за {seconds} с.";

    public static async Task<ProviderResult> RunAsync(
        ProcessStartInfo startInfo, string providerName, string prompt, int timeoutSeconds,
        CancellationToken deadline = default, CliProxy? proxy = null)
    {
        string Redact(string detail) => proxy?.Redact(detail, startInfo) ?? detail;

        int seconds = EffectiveTimeout(timeoutSeconds);
        using var timeout = deadline.CanBeCanceled ? null : new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var token = timeout?.Token ?? deadline;
        if (token.IsCancellationRequested)
            return new(false, TimeoutMessage(providerName, seconds));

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
            return new(false, $"Не удалось запустить {providerName} CLI. Проверьте установку и путь к программе.\n\n{Redact(ex.Message)}");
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
            return new(false, $"Не удалось подготовить запуск {providerName} CLI.\n\n{Redact(ex.Message)}");
        }

        try
        {
            var stdout = stdoutReader.ReadToEndAsync(token);
            var stderr = stderrReader.ReadToEndAsync(token);
            var stdin = SendPromptAsync(process.StandardInput, prompt, job != null, token);
            // Bound the wait even if a redirected pipe cannot cancel its pending I/O yet.
            await Task.WhenAll(stdout, stderr, stdin, process.WaitForExitAsync(token))
                .WaitAsync(token).ConfigureAwait(false);

            var output = stdout.Result.Trim();
            int exitCode = process.ExitCode;
            if (exitCode == 0 && output.Length != 0)
                return new(true, output, Redact(stderr.Result));

            var summary = exitCode == 0
                ? $"Пустой ответ от {providerName}."
                : $"{providerName} CLI завершился с кодом {exitCode}.";
            var detail = stderr.Result.Trim();
            if (detail.Length == 0)
                detail = output;
            return new(false, detail.Length == 0 ? summary : $"{summary}\n\n{Redact(detail)}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            var message = TimeoutMessage(providerName, seconds);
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
                message += $"\n\nНе удалось завершить процесс: {Redact(ex.Message)}";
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
