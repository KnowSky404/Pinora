using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Forms = System.Windows.Forms;

namespace Pinora.App;

public partial class PinoraApplication : Application
{
    private readonly long started = System.Diagnostics.Stopwatch.GetTimestamp();
    private Mutex? instance;
    private TrayIcon? tray;
    private HotkeyWindow? messages;
    private PinWindows? pins;
    private CaptureController? capture;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool smokeTest = Array.Exists(e.Args, argument => argument == "--startup-smoke-test");
        instance = new Mutex(false, @"Local\KnowSky404.Pinora.Native", out bool first);
        if (!first)
        {
            Shutdown(smokeTest ? 2 : 0);
            return;
        }

        try
        {
            pins = new PinWindows();
            capture = new CaptureController(pins, ShowError);
            messages = new HotkeyWindow(capture.Start, capture.Cancel);
            tray = new TrayIcon(capture.Start, () => Shutdown(), messages.RegistrationError);
        }
        catch (Exception exception)
        {
            if (!smokeTest)
                ShowError("Pinora could not start.", exception);

            Shutdown(1);
            return;
        }

        if (smokeTest)
        {
            Dispatcher.InvokeAsync(() => Shutdown(messages.RegistrationError == 0 ? 0 : 3),
                DispatcherPriority.ApplicationIdle);
        }
        else if (messages.RegistrationError != 0)
        {
            tray.ShowMessage("Ctrl+Shift+9 is unavailable. You can still capture from the tray.",
                Forms.ToolTipIcon.Warning);
        }

        CaptureMetrics.Log.AppReady(CaptureMetrics.Elapsed(started));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        capture?.Stop();
        pins?.CloseAll();
        messages?.Dispose();
        tray?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }

    private void ShowError(string message, Exception exception)
    {
        CaptureMetrics.Log.OperationFailed(exception.HResult);
        if (tray != null)
            tray.ShowMessage(message, Forms.ToolTipIcon.Error);
        else
            MessageBox.Show(message, "Pinora Native", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
