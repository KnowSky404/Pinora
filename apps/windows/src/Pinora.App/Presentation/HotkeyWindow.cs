using System;
using System.Windows.Interop;
using System.Windows.Input;
using Pinora.Core;
using System.Windows.Threading;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed class HotkeyWindow : IDisposable
{
    private const int CaptureId = 1;
    private readonly HwndSource source;
    private bool registered;
    private DispatcherTimer? retry;
    internal event Action? Restored;
    public Action Trigger { get; set; }
    public CaptureShortcut? Shortcut { get; }
    private bool disposed;
    private readonly Action cancel;

    public HotkeyWindow(Action capture, Action cancel) : this(capture, cancel, CaptureShortcut.Digit(9)) { }

    public HotkeyWindow(Action capture, Action cancel, CaptureShortcut? shortcut)
    {
        Trigger = capture;
        Shortcut = shortcut;
        this.cancel = cancel;
        source = new HwndSource(new HwndSourceParameters(Ui.PinoraNotifications)
        {
            WindowStyle = unchecked((int)0x80000000)
        });
        source.AddHook(HandleMessage);
        if (shortcut != null && !TryRegister())
        {
            retry = new DispatcherTimer(DispatcherPriority.Background, source.Dispatcher)
                { Interval = TimeSpan.FromSeconds(3) };
            retry.Tick += Retry;
            retry.Start();
        }
    }

    private void Retry(object? sender, EventArgs e) => TryRegister();

    internal bool TryRegister()
    {
        if (disposed || Shortcut == null) return false;
        if (registered) return true;
        RegistrationError = NativeDesktop.RegisterCaptureHotkey(source.Handle, CaptureId,
            KeyInterop.VirtualKeyFromKey(ShortcutKeys.ToKey(Shortcut)), Shortcut);
        registered = RegistrationError == 0;
        if (registered && retry != null)
        {
            StopRetry();
            Restored?.Invoke();
        }
        return registered;
    }

    private void StopRetry()
    {
        if (retry == null) return;
        retry.Stop();
        retry.Tick -= Retry;
        retry = null;
    }

    internal nint Handle => source.Handle;
    public int RegistrationError { get; private set; }
    internal string? UnavailableShortcut => RegistrationError == 0 ? null : Shortcut?.ToString();

    private nint HandleMessage(nint window, int message, nint parameter, nint data, ref bool handled)
    {
        if (message == NativeDesktop.HotkeyMessage && parameter == CaptureId)
        {
            handled = true;
            if (registered)
            {
                var action = Trigger;
                source.Dispatcher.InvokeAsync(() =>
                {
                    if (!disposed && action == Trigger)
                        action();
                }, DispatcherPriority.Input);
            }
        }

        if (message == NativeDesktop.DisplayChangeMessage ||
            (message == NativeDesktop.SettingChangeMessage && parameter == 0x002f))
        {
            source.Dispatcher.InvokeAsync(cancel, DispatcherPriority.Send);
        }

        return 0;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        StopRetry();
        if (registered)
            NativeDesktop.ReleaseHotkey(source.Handle, CaptureId);

        source.RemoveHook(HandleMessage);
        source.Dispose();
    }
}
