using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Pinora.Core;
using System.Windows;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Forms = System.Windows.Forms;

namespace Pinora.App;

public partial class PinoraApplication : Application
{
    private readonly long started = System.Diagnostics.Stopwatch.GetTimestamp();
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pinora Native", "capture.json");
    private CapturePreferences preferences = new();
    private PreferencesWindow? settings;
    private Mutex? instance;
    private TrayIcon? tray;
    private HotkeyWindow? messages;
    private PinWindows? pins;
    private CaptureController? capture;
    private ImportController? importer;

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
            importer = new ImportController(pins, ShowError, message => tray?.ShowMessage(message, Forms.ToolTipIcon.Info));
            capture = new CaptureController(pins, ShowError, message => tray?.ShowMessage(message, Forms.ToolTipIcon.Info));
            pins.Dropped = path =>
            {
                if (settings == null && capture?.IsBusy == false)
                    importer.Start(false, path);
            };
            bool invalid = false;
            if (!smokeTest && File.Exists(SettingsPath))
            {
                try
                {
                    preferences = CapturePreferences.Read(SettingsPath);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                {
                    invalid = true;
                }
            }
            capture.Preferences = preferences;
            messages = new HotkeyWindow(StartCapture, capture.LayoutChanged, preferences.Shortcut);
            tray = CreateTray(messages, preferences);
            if (invalid)
                tray.ShowMessage("Capture settings unavailable. Using defaults for this session.", Forms.ToolTipIcon.Warning);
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
            tray.ShowMessage($"{preferences.Shortcut} is unavailable. You can still capture from the tray.",
                Forms.ToolTipIcon.Warning);
        }

        CaptureMetrics.Log.AppReady(CaptureMetrics.Elapsed(started));
    }

    private TrayIcon CreateTray(HotkeyWindow hotkey, CapturePreferences values) =>
        new(StartCapture, () => Shutdown(), hotkey.RegistrationError, values.Shortcut?.ToString(),
            OpenSettings, () => { capture?.Cancel(); importer?.Cancel(); }, () => ManagePins(p => p.HideForCapture()),
            () => ManagePins(p => p.ShowAll()),
            () => ManagePins(p => p.Gather(Pinora.Platform.Windows.NativeDesktop.CursorPosition())),
            () =>
            {
                if (settings == null && importer?.IsBusy != true)
                    capture?.StartWhiteboard();
            },
            clipboard =>
            {
                if (settings == null && capture?.IsBusy == false)
                    importer?.Start(clipboard);
            },
            () =>
            {
                if (settings == null && importer?.IsBusy != true)
                    capture?.ShowRecent();
            },
            () =>
            {
                if (settings == null && importer?.IsBusy != true)
                    capture?.Translate();
            },
            () => ManagePins(p => p.RecoverClicks()), () => pins?.Remember == true,
            () => ManagePins(p => p.Remember = !p.Remember), () => ManagePins(p => p.Reopen()));

    private void ManagePins(Action<PinWindows> action)
    {
        if (capture!.IsBusy || settings != null)
            return;
        try
        {
            action(pins!);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError("Could not update the pins. Try again.", error);
        }
    }

    private void StartCapture()
    {
        if (settings == null && importer?.IsBusy != true)
            capture!.Start();
    }

    private void OpenSettings()
    {
        if (settings != null || capture!.IsBusy || importer?.IsBusy == true)
            return;

        settings = new PreferencesWindow(preferences, ApplySettings);
        try
        {
            settings.ShowDialog();
        }
        finally
        {
            settings = null;
        }
    }

    private void ApplySettings(CapturePreferences values)
    {
        // Reserve the new combination before replacing the old binding or settings file.
        if (File.Exists(SettingsPath))
            CapturePreferences.Read(SettingsPath);
        if (values.Shortcut != preferences.Shortcut || messages!.RegistrationError != 0)
        {
            var next = new HotkeyWindow(StartCapture, capture!.LayoutChanged, values.Shortcut);
            TrayIcon? nextTray = null;
            try
            {
                if (next.RegistrationError != 0)
                    throw new InvalidOperationException();
                nextTray = CreateTray(next, values);
                values.Save(SettingsPath);
            }
            catch
            {
                nextTray?.Dispose();
                next.Dispose();
                throw;
            }
            messages!.Dispose();
            tray!.Dispose();
            messages = next;
            tray = nextTray;
        }
        else
            values.Save(SettingsPath);

        preferences = values;
        capture!.Preferences = values;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        importer?.Cancel();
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
