using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using ScreenHelper.Capture;
using ScreenHelper.Native;
using ScreenHelper.Providers;
using ScreenHelper.Ui;
using WinForms = System.Windows.Forms;
using WpfApp = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace ScreenHelper;

/// <summary>
/// Owns the app lifetime: the tray icon, the global hotkey, and the
/// capture → query → show-answer pipeline.
/// </summary>
internal sealed class AppController : IDisposable
{
    private readonly WpfApp _app;
    private readonly Settings _settings;
    private readonly IScreenshotProvider _provider;
    private readonly HotKeyManager _hotKeys = new();

    private WinForms.NotifyIcon? _tray;
    private IntPtr _trayIconHandle = IntPtr.Zero;

    private ResultWindow? _resultWindow;

    public AppController(WpfApp app)
    {
        _app = app;
        _settings = Settings.Load();
        _provider = ScreenshotProviders.Create(_settings);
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
        string? filePath = null;
        try
        {
            // Close any previous answer so it can't leak into the fresh shot, then grab a
            // clean full-screen capture of the whole virtual desktop.
            CloseResultWindow();

            string workDir = Path.Combine(Path.GetTempPath(), "ScreenHelper");
            string fileName = $"shot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
            filePath = Path.Combine(workDir, fileName);

            using (var full = ScreenCapture.CaptureVirtualScreen())
                ScreenCapture.SavePng(full, filePath);

            window = ShowLoadingWindow();
            string prompt = _settings.PromptTemplate.Replace("{FILE}", fileName);
            var result = await _provider.AskAsync(filePath, prompt);

            if (!window.IsLoaded)
                return;

            if (result.Success)
                window.ShowResult(result.Text);
            else
                window.ShowError(result.Text);
        }
        catch (Exception ex)
        {
            if (window == null)
                ShowLoadingWindow().ShowError($"Ошибка: {ex.Message}");
            else if (window.IsLoaded)
                window.ShowError($"Ошибка вызова {_provider.Name}: {ex.Message}");
        }
        finally
        {
            if (filePath != null)
                TryDelete(filePath);
        }
    }

    // ----- Result window helpers -----

    private ResultWindow ShowLoadingWindow()
    {
        CloseResultWindow();
        var window = new ResultWindow(_provider.Name, _settings.ResultDismissDelay);
        // If the user dismisses it before the answer arrives, forget it so a late
        // response can't touch a closed window.
        window.Closed += (_, _) => { if (ReferenceEquals(_resultWindow, window)) _resultWindow = null; };
        _resultWindow = window;
        window.Show();
        return window;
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
            if (!File.Exists(Settings.ConfigPath))
                _settings.Save();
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
