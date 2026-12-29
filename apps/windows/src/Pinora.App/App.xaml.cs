using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.IO;
using System.Text.Json;
using System.Threading;
using Pinora.Core;
using Pinora.Platform.Windows;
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
    private Appearance? appearance;
    private TrayIcon? tray;
    private HotkeyWindow? messages, pinKey;
    private PinWindows? pins;
    private CaptureController? capture;
    private ImportController? importer;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Mutex.TryOpenExisting(@"Local\com.knowsky404.pinora.setup", out var setup))
        {
            setup.Dispose();
            Shutdown(4);
            return;
        }
        bool smokeTest = Array.Exists(e.Args, argument => argument == "--startup-smoke-test");
        instance = new Mutex(false, @"Local\KnowSky404.Pinora.Native", out bool first);
        if (!first)
        {
            Shutdown(smokeTest ? 2 : 0);
            return;
        }

        try
        {
            ShellIdentity.Apply();
            pins = new PinWindows();
            bool groupError = false;
            if (!smokeTest)
            {
                try
                {
                    if (await Task.Run(PinWindows.SavedGroups.Read) is { } layout) pins.RestoreLayout(layout);
                }
                catch (Exception) { groupError = true; }
            }
            importer = new ImportController(pins, ShowError, message => tray?.ShowMessage(message, Forms.ToolTipIcon.Info));
            capture = new CaptureController(pins, ShowError, message => tray?.ShowMessage(message, Forms.ToolTipIcon.Info),
                settingsWindow: () => settings);
            pins.Output = capture.PinOutput;
            pins.Dropped = path =>
            {
                if (!SettingsActive && capture?.IsBusy == false)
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
            pinKey = new HotkeyWindow(PinClipboard, capture.LayoutChanged, preferences.PinShortcut);
            tray = CreateTray(messages, preferences);
            messages.Restored += () => tray?.CaptureShortcutRestored(messages.Shortcut!.ToString());
            tray.UpdatePinShortcut(pinKey.Shortcut?.ToString(), pinKey.RegistrationError);
            pinKey.Restored += () => tray?.UpdatePinShortcut(pinKey.Shortcut?.ToString(), 0);
            appearance = new Appearance(this, dark => tray?.SetTheme(dark));
            appearance.Apply(preferences.Theme);
            pins.Preferences = preferences;
            capture.StylesChanged = RememberStyles;
            if (pinKey.RegistrationError != 0)
                tray.ShowMessage(Ui.PinShortcutUnavailableUseTheTray, Forms.ToolTipIcon.Warning);
            if (groupError)
                tray.ShowMessage(Ui.Chinese ? "无法读取已保存分组。使用默认分组，原文件未更改。" :
                    "Cannot load pin groups. Using defaults without changing the file.", Forms.ToolTipIcon.Warning);
            if (invalid)
                tray.ShowMessage(Ui.CaptureSettingsUnavailableUsingDefaultsFor, Forms.ToolTipIcon.Warning);
            if (!smokeTest && Array.Exists(e.Args, argument => argument == "--open-settings"))
                OpenSettings();
        }
        catch (Exception exception)
        {
            if (!smokeTest)
                ShowError(Ui.PinoraCouldNotStart, exception);

            Shutdown(1);
            return;
        }

        if (smokeTest)
        {
            _ = Dispatcher.InvokeAsync(() => Shutdown(messages.RegistrationError == 0 ? 0 : 3),
                DispatcherPriority.ApplicationIdle);
        }
        else if (messages.RegistrationError != 0)
        {
            tray.ShowMessage((Ui.Chinese ? $"{preferences.Shortcut} 不可用，仍可从托盘截图。" : $"{preferences.Shortcut} is unavailable. You can still capture from the tray."),
                Forms.ToolTipIcon.Warning);
        }

        CaptureMetrics.Log.AppReady(CaptureMetrics.Elapsed(started));
    }

    private async void ExitFromTray()
    {
        if (capture == null || await capture.PrepareExit(() =>
            MessageBox.Show(Ui.Chinese ? "暂存重试失败，已删除的图片可能在重启后出现。仍要退出吗？" :
                "Cache retry failed. Deleted images may return on restart. Exit anyway?",
                "Pinora", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes))
            Shutdown();
    }

    private TrayIcon CreateTray(HotkeyWindow hotkey, CapturePreferences values) =>
        new(() => StartCapture(fromTray: true), ExitFromTray, hotkey.RegistrationError, values.Shortcut?.ToString(),
            () => OpenSettings(), () => { capture?.Cancel(); importer?.Cancel(); }, () => ManagePins(p => p.HideAll()),
            () => ManagePins(p => p.ShowAll()),
            () => ManagePins(p => p.Gather(Pinora.Platform.Windows.NativeDesktop.CursorPosition())),
            () =>
            {
                if (!SettingsActive && importer?.IsBusy != true)
                    capture?.StartWhiteboard();
            },
            clipboard =>
            {
                if (!SettingsActive && capture?.IsBusy == false)
                    importer?.Start(clipboard);
            },
            () =>
            {
                if (!SettingsActive && importer?.IsBusy != true)
                    capture?.ShowRecent();
            },
            () =>
            {
                if (!SettingsActive && importer?.IsBusy != true)
                    capture?.Translate();
            },
            RestorePinInteraction, () => pins?.Remember == true,
            () => ManagePins(p => p.Remember = !p.Remember), () => ManagePins(p => p.Reopen()),
            () =>
            {
                if (!SettingsActive && importer?.IsBusy != true)
                {
                    capture?.StartGraphicsCapture();
                }
            }, () => pins?.Entries() ?? [], id => ManagePins(p => p.Recover(id)),
            () => ManagePins(p => p.ManageGroups()), () => OpenSettings(about: true),
            () => pins?.ClickThroughCount ?? 0, () => capture?.LastQuickSave != null, () => capture?.RevealQuickSave());

    private bool SettingsActive => settings is { IsVisible: true, WindowState: not WindowState.Minimized };

    // Removing click-through only changes the HWND flag. It is safe even while the
    // settings dialog is open or capture has temporarily hidden these windows.
    private void RestorePinInteraction()
    {
        try { pins?.RecoverClicks(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError(Ui.CouldNotUpdateThePinsTry, error);
        }
    }

    private void ManagePins(Action<PinWindows> action)
    {
        if (capture!.IsBusy || SettingsActive)
            return;
        try
        {
            action(pins!);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError(Ui.CouldNotUpdateThePinsTry, error);
        }
    }

    private void PinClipboard()
    {
        if (settings?.RecordRegistered(preferences.PinShortcut) == true) return;
        if (capture?.IsBusy == false)
            importer?.Start(true);
    }

    private void StartCapture() => StartCapture(fromTray: false);

    private void StartCapture(bool fromTray) => RouteCapture(settings, preferences.Shortcut,
        importer?.IsBusy == true || capture!.IsBusy, capture!.Start, fromTray, capture!.PauseScroll);

    internal static void RouteCapture(PreferencesWindow? settings, CaptureShortcut? shortcut,
        bool busy, Action start, bool fromTray = false, Action? pauseScroll = null)
    {
        if (settings?.RecordRegistered(shortcut) == true) return;
        if (busy)
        {
            if (!fromTray) pauseScroll?.Invoke();
            return;
        }
        if (fromTray && settings?.IsVisible == true) settings.Hide();
        start();
    }

    private void OpenSettings(bool about = false)
    {
        if (capture!.IsBusy || importer?.IsBusy == true) return;
        if (settings != null)
        {
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            if (about) settings.ShowAbout();
            if (!settings.IsVisible) settings.Show();
            settings.Activate();
            return;
        }

        settings = new PreferencesWindow(preferences, ApplySettings, startCapture: StartCapture);
        settings.Closed += (_, _) => settings = null;
        if (about) settings.ShowAbout();
        settings.Show();
    }

    private void ApplySettings(CapturePreferences values)
    {
        // Reserve the new combination before replacing the old binding or settings file.
        if (File.Exists(SettingsPath))
            CapturePreferences.Read(SettingsPath);
        var oldCapture = messages!;
        var oldPin = pinKey!;
        var added = new System.Collections.Generic.List<HotkeyWindow>();
        HotkeyWindow Reserve(CaptureShortcut? shortcut, Action trigger)
        {
            if (shortcut != null)
            {
                if (oldCapture.RegistrationError == 0 && oldCapture.Shortcut == shortcut)
                    return oldCapture;
                if (oldPin.RegistrationError == 0 && oldPin.Shortcut == shortcut)
                    return oldPin;
            }
            var next = new HotkeyWindow(trigger, capture!.LayoutChanged, shortcut);
            added.Add(next);
            if (next.RegistrationError != 0)
                throw new InvalidOperationException();
            return next;
        }
        TrayIcon? nextTray = null;
        HotkeyWindow nextCapture, nextPin;
        try
        {
            if (values.Shortcut != null && values.PinShortcut == values.Shortcut)
                throw new InvalidOperationException();
            nextCapture = Reserve(values.Shortcut, StartCapture);
            nextPin = Reserve(values.PinShortcut, PinClipboard);
            nextTray = CreateTray(nextCapture, values);
            nextTray.UpdatePinShortcut(nextPin.Shortcut?.ToString(), nextPin.RegistrationError);
            values.Save(SettingsPath);
        }
        catch
        {
            nextTray?.Dispose();
            foreach (var item in added)
                item.Dispose();
            throw;
        }
        nextCapture.Trigger = StartCapture;
        nextPin.Trigger = PinClipboard;
        foreach (var old in new[] { oldCapture, oldPin })
            if (old != nextCapture && old != nextPin)
                old.Dispose();
        tray!.Dispose();
        messages = nextCapture;
        pinKey = nextPin;
        tray = nextTray;
        preferences = values;
        capture!.Preferences = pins!.Preferences = values;
        appearance!.Apply(values.Theme);
    }

    private async Task RememberStyles(Dictionary<string, AnnotationPreset> styles)
    {
        var current = preferences;
        // A capture can finish while the same settings draft is still open. Serialize
        // its explicit save with the background write, including the dispatcher handoff.
        var draft = settings;
        if (draft != null) draft.SaveButton.IsEnabled = false;
        try
        {
            var next = await Task.Run(() => current.SaveStyles(SettingsPath, styles));
            if (ReferenceEquals(current, preferences))
            {
                preferences = capture!.Preferences = pins!.Preferences = next;
                settings?.RefreshRememberedStyles(next);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            tray?.ShowMessage(Ui.Chinese ? "未保存标注样式，请检查设置文件。" :
                "Could not save annotation styles. Check the settings file.", Forms.ToolTipIcon.Warning);
        }
        finally
        {
            if (draft != null) draft.SaveButton.IsEnabled = true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        importer?.Cancel();
        capture?.Stop();
        appearance?.Dispose();
        pins?.CloseAll();
        messages?.Dispose();
        pinKey?.Dispose();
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
            MessageBox.Show(message, "Pinora", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
