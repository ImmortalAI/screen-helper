using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using ScreenHelper.Capture;
using ScreenHelper.Claude;
using ScreenHelper.Native;
using ScreenHelper.Ui;
using WinForms = System.Windows.Forms;
using WpfApp = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace ScreenHelper;

/// <summary>
/// Owns the app lifetime: the tray icon, the global hotkey, and the
/// capture → select → query → show-answer pipeline.
/// </summary>
internal sealed class AppController : IDisposable
{
    private readonly WpfApp _app;
    private readonly Settings _settings;
    private readonly ClaudeClient _claude;
    private readonly HotKeyManager _hotKeys = new();

    private WinForms.NotifyIcon? _tray;
    private IntPtr _trayIconHandle = IntPtr.Zero;

    private ResultWindow? _resultWindow;

    public AppController(WpfApp app)
    {
        _app = app;
        _settings = Settings.Load();
        _claude = new ClaudeClient(_settings);
    }

    public void Start()
    {
        SetupTray();
        SetupHotKey();
    }

    // ----- Setup -----

    private void SetupHotKey()
    {
        _hotKeys.Pressed += () => _app.Dispatcher.Invoke(RunCaptureFlow);

        HotKey parsed;
        try
        {
            parsed = HotKey.Parse(_settings.Hotkey);
        }
        catch (Exception ex)
        {
            Notify("Неверный хоткей", $"'{_settings.Hotkey}': {ex.Message}. Используется меню в трее.");
            return;
        }

        if (!_hotKeys.Register(parsed))
        {
            Notify("Хоткей занят",
                $"Не удалось зарегистрировать {parsed.Display}. Возможно, он уже используется другой программой. " +
                "Скриншот можно сделать через меню в трее.");
        }
        else if (_tray != null)
        {
            _tray.Text = $"Screen Helper — {parsed.Display}";
        }
    }

    private void SetupTray()
    {
        var menu = new WinForms.ContextMenuStrip();

        var capture = new WinForms.ToolStripMenuItem("Сделать скриншот");
        capture.Click += (_, _) => _app.Dispatcher.Invoke(RunCaptureFlow);
        menu.Items.Add(capture);

        var config = new WinForms.ToolStripMenuItem("Открыть config.json");
        config.Click += (_, _) => OpenConfig();
        menu.Items.Add(config);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var exit = new WinForms.ToolStripMenuItem("Выход");
        exit.Click += (_, _) => _app.Shutdown();
        menu.Items.Add(exit);

        _tray = new WinForms.NotifyIcon
        {
            Icon = CreateTrayIcon(out _trayIconHandle),
            Visible = true,
            Text = "Screen Helper",
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => _app.Dispatcher.Invoke(RunCaptureFlow);
    }

    // ----- Main flow -----

    private async void RunCaptureFlow()
    {
        ResultWindow? window = null;
        try
        {
            // Close any previous answer so it can't leak into the fresh shot, then grab a
            // clean full-screen capture of the whole virtual desktop.
            CloseResultWindow();

            string workDir = Path.Combine(Path.GetTempPath(), "ScreenHelper");
            string fileName = $"shot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
            string filePath = Path.Combine(workDir, fileName);

            using (var full = ScreenCapture.CaptureVirtualScreen())
                ScreenCapture.SavePng(full, filePath);

            window = ShowLoadingWindow();
            await QueryClaudeAsync(window, fileName, workDir, filePath);
        }
        catch (Exception ex)
        {
            ShowErrorInResult(window, $"Ошибка: {ex.Message}");
        }
    }

    private async Task QueryClaudeAsync(ResultWindow window, string fileName, string workDir, string filePath)
    {
        string prompt = _settings.PromptTemplate.Replace("{FILE}", fileName);

        ClaudeResult result;
        try
        {
            result = await _claude.AskAsync(prompt, workDir);
        }
        catch (Exception ex)
        {
            ShowErrorInResult(window, $"Ошибка вызова Claude: {ex.Message}");
            return;
        }
        finally
        {
            TryDelete(filePath);
        }

        // The user may have dismissed this popup while Claude was thinking.
        if (!window.IsLoaded)
            return;

        if (result.Success)
            window.ShowResult(result.Output);
        else
            window.ShowError(string.IsNullOrWhiteSpace(result.Error) ? "Пустой ответ от Claude." : result.Error);
    }

    // ----- Result window helpers -----

    private ResultWindow ShowLoadingWindow()
    {
        CloseResultWindow();
        var window = new ResultWindow(DismissDelay());
        // If the user dismisses it before the answer arrives, forget it so a late
        // response can't touch a closed window.
        window.Closed += (_, _) => { if (ReferenceEquals(_resultWindow, window)) _resultWindow = null; };
        _resultWindow = window;
        window.Show();
        return window;
    }

    /// <summary>Shows an error in the given window, or in a fresh one if none was created yet.</summary>
    private void ShowErrorInResult(ResultWindow? window, string message)
    {
        if (window == null || !window.IsLoaded)
        {
            window = ShowLoadingWindow();
        }
        window.ShowError(message);
    }

    /// <summary>
    /// Auto-hide delay from settings, sanitized: NaN/Infinity fall back to the default,
    /// non-positive means "never auto-hide", and the value is capped so TimeSpan can't overflow.
    /// </summary>
    private TimeSpan DismissDelay()
    {
        double seconds = _settings.AutoHideSeconds;
        if (double.IsNaN(seconds) || double.IsInfinity(seconds))
            seconds = 5;
        if (seconds <= 0)
            return TimeSpan.Zero; // ResultWindow treats this as "no auto-dismiss"
        return TimeSpan.FromSeconds(Math.Min(seconds, 3600));
    }

    private void CloseResultWindow()
    {
        if (_resultWindow != null)
        {
            var w = _resultWindow;
            _resultWindow = null;
            try { w.Close(); } catch { /* already closing */ }
        }
    }

    // ----- Tray helpers -----

    private void OpenConfig()
    {
        try
        {
            _settings.Save(); // make sure the file exists before opening
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Settings.ConfigPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось открыть config.json:\n" + ex.Message,
                "Screen Helper", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Notify(string title, string message)
    {
        if (_tray != null)
        {
            _tray.BalloonTipTitle = title;
            _tray.BalloonTipText = message;
            _tray.ShowBalloonTip(6000);
        }
        else
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>Draws a tiny "capture" glyph and turns it into a tray icon.</summary>
    private static Icon CreateTrayIcon(out IntPtr handle)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bg = new SolidBrush(Color.FromArgb(0xFF, 0x14, 0x18, 0x21));
            g.FillEllipse(bg, 0, 0, 31, 31);

            using var ring = new Pen(Color.FromArgb(0xFF, 0x4F, 0xC3, 0xF7), 3f);
            g.DrawEllipse(ring, 9, 9, 13, 13);

            using var dot = new SolidBrush(Color.FromArgb(0xFF, 0xEA, 0xF2, 0xF8));
            g.FillEllipse(dot, 22, 6, 4, 4);
        }

        handle = bmp.GetHicon();
        return Icon.FromHandle(handle);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best-effort temp cleanup */ }
    }

    public void Dispose()
    {
        // Kill any in-flight Claude CLI request first, or exiting the tray leaves it orphaned.
        _claude.TerminateAll();

        _hotKeys.Dispose();

        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Icon?.Dispose();
            _tray.Dispose();
            _tray = null;
        }

        if (_trayIconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_trayIconHandle);
            _trayIconHandle = IntPtr.Zero;
        }
    }
}
