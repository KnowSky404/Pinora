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
    private readonly bool registered;
    private readonly Action capture;
    private readonly Action cancel;

    public HotkeyWindow(Action capture, Action cancel) : this(capture, cancel, CaptureShortcut.Digit(9)) { }

    public HotkeyWindow(Action capture, Action cancel, CaptureShortcut? shortcut)
    {
        this.capture = capture;
        this.cancel = cancel;
        source = new HwndSource(new HwndSourceParameters("Pinora Native notifications")
        {
            WindowStyle = unchecked((int)0x80000000)
        });
        source.AddHook(HandleMessage);
        if (shortcut != null)
        {
            var key = shortcut.Code[0] switch
            {
                'D' => Key.D0 + (shortcut.Code[^1] - '0'),
                'K' => Key.A + (shortcut.Code[^1] - 'A'),
                _ => Enum.Parse<Key>(shortcut.Code)
            };
            RegistrationError = NativeDesktop.RegisterCaptureHotkey(source.Handle, CaptureId,
                KeyInterop.VirtualKeyFromKey(key), shortcut);
            registered = RegistrationError == 0;
        }
    }

    internal nint Handle => source.Handle;
    public int RegistrationError { get; }

    private nint HandleMessage(nint window, int message, nint parameter, nint data, ref bool handled)
    {
        if (message == NativeDesktop.HotkeyMessage && parameter == CaptureId)
        {
            handled = true;
            if (registered)
                source.Dispatcher.InvokeAsync(capture, DispatcherPriority.Input);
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
        if (registered)
            NativeDesktop.ReleaseHotkey(source.Handle, CaptureId);

        source.RemoveHook(HandleMessage);
        source.Dispose();
    }
}
