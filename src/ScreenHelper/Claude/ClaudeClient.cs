using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenHelper.Claude;

/// <summary>Result of a Claude CLI invocation.</summary>
public sealed record ClaudeResult(bool Success, string Output, string Error, int ExitCode);

/// <summary>
/// Runs the installed <c>claude</c> CLI in print mode. The prompt is delivered via
/// stdin (so no shell-quoting headaches), and the working directory is set to the folder
/// that holds the screenshot, so a bare filename in the prompt is enough for Claude's
/// Read tool to open it.
/// </summary>
public sealed class ClaudeClient
{
    private readonly Settings _settings;

    // Live CLI processes, so we can kill them (and their child `claude`) if the app exits
    // mid-request — otherwise the detached process tree keeps running.
    private readonly object _lock = new();
    private readonly HashSet<Process> _running = new();

    public ClaudeClient(Settings settings) => _settings = settings;

    public async Task<ClaudeResult> AskAsync(
        string prompt, string workingDirectory, CancellationToken cancellationToken = default)
    {
        var psi = BuildStartInfo(workingDirectory);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        process.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new ClaudeResult(false, "",
                $"Не удалось запустить '{_settings.ClaudeExecutable}'. " +
                $"Убедитесь, что Claude CLI установлен и доступен в PATH.\n\n{ex.Message}", -1);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        Register(process);

        try
        {
            // Feed the prompt through stdin, then close it so Claude knows input is complete.
            try
            {
                await process.StandardInput.WriteAsync(prompt);
                process.StandardInput.Close();
            }
            catch
            {
                // If the process died immediately, the wait below reports the real error.
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(5, _settings.TimeoutSeconds)));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                var reason = timeout.IsCancellationRequested
                    ? $"Claude CLI не ответил за {_settings.TimeoutSeconds} с."
                    : "Запрос отменён.";
                return new ClaudeResult(false, stdout.ToString(), reason, -1);
            }

            // Ensure the async readers have flushed everything.
            process.WaitForExit();

            var output = stdout.ToString().Trim();
            var error = stderr.ToString().Trim();
            bool ok = process.ExitCode == 0 && output.Length > 0;

            if (!ok && output.Length == 0 && error.Length == 0)
                error = $"Claude CLI завершился с кодом {process.ExitCode} без вывода.";

            return new ClaudeResult(ok, output, error, process.ExitCode);
        }
        finally
        {
            Unregister(process);
        }
    }

    /// <summary>
    /// Kills every in-flight CLI invocation and its child processes. Called synchronously on
    /// app shutdown so a request that's still running doesn't leave `claude` orphaned.
    /// </summary>
    public void TerminateAll()
    {
        Process[] snapshot;
        lock (_lock)
        {
            snapshot = new Process[_running.Count];
            _running.CopyTo(snapshot);
        }

        foreach (var process in snapshot)
            TryKill(process);
    }

    private void Register(Process process)
    {
        lock (_lock)
            _running.Add(process);
    }

    private void Unregister(Process process)
    {
        lock (_lock)
            _running.Remove(process);
    }

    private ProcessStartInfo BuildStartInfo(string workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory,
        };

        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        if (isWindows)
        {
            // On Windows `claude` is typically a .cmd shim, which UseShellExecute=false
            // won't resolve directly — route through cmd.exe. Flag args have no spaces,
            // and the prompt goes via stdin, so quoting stays trivial.
            psi.FileName = "cmd.exe";
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(_settings.ClaudeExecutable);
        }
        else
        {
            psi.FileName = _settings.ClaudeExecutable;
        }

        psi.ArgumentList.Add("-p"); // print mode: read prompt from stdin, print answer, exit
        foreach (var arg in _settings.ClaudeExtraArgs)
            psi.ArgumentList.Add(arg);

        return psi;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best-effort.
        }
    }
}
