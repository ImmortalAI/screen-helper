using System;
using System.Windows;
using System.Windows.Threading;
using ScreenHelper.Providers;

namespace ScreenHelper;

public partial class App : Application
{
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (CliWorker.TryRun(e.Args, out int exitCode))
        {
            Shutdown(exitCode);
            return;
        }

        base.OnStartup(e);

        // A background/tray app: keep running even though no window is shown at startup.
        DispatcherUnhandledException += OnUnhandledException;

        try
        {
            _controller = new AppController(this);
            _controller.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Не удалось запустить Screen Helper:\n\n" + ex,
                "Screen Helper",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Don't let a single failed capture/query take down the tray app.
        MessageBox.Show(
            "Произошла ошибка:\n\n" + e.Exception.Message,
            "Screen Helper",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
