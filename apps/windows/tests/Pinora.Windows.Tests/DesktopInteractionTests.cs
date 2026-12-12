using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class DesktopInteractionTests(Xunit.Abstractions.ITestOutputHelper log)
{
    [Fact]
    public Task CaptureCancellationClosesNestedDialogsAndAllowsReopening() => StaThread.Run(() =>
    {
        var controller = new CaptureController(new PinWindows(), (_, error) => throw error);
        for (int i = 0; i < 2; i++)
        {
            Window editor = new() { Width = 240, Height = 160 };
            Window ocr = new() { Width = 180, Height = 100 };
            bool closedBoth = false;
            editor.Loaded += (_, _) => editor.Dispatcher.InvokeAsync(() =>
            {
                ocr.Loaded += (_, _) => ocr.Dispatcher.InvokeAsync(controller.Cancel);
                controller.ShowDialog(ocr);
                closedBoth = !editor.IsVisible && !ocr.IsVisible;
                if (editor.IsVisible)
                    editor.Close();
            });
            controller.ShowDialog(editor);
            Assert.True(closedBoth);
        }
    });

    [Fact]
    public Task HotkeyConflictLeavesTrayAvailableAndExitReleasesRegistration() => StaThread.Run(() =>
    {
        int captures = 0;
        int cancellations = 0;
        bool exited = false;
        using (HotkeyWindow owner = new(() => captures++, () => cancellations++))
        {
            Assert.Equal(0, owner.RegistrationError);
            using HotkeyWindow conflict = new(() => captures++, () => cancellations++);
            Assert.NotEqual(0, conflict.RegistrationError);
            using TrayIcon tray = new(() => captures++, () => exited = true, conflict.RegistrationError);
            Assert.False(tray.Menu.Items[1].Enabled);

            tray.Menu.Items[0].PerformClick();
            PumpDispatcher();
            Assert.Equal(1, captures);

            SendMessage(owner.Handle, NativeDesktop.HotkeyMessage, 1, 0);
            SendMessage(conflict.Handle, NativeDesktop.HotkeyMessage, 1, 0);
            PumpDispatcher();
            Assert.Equal(2, captures);

            SendMessage(owner.Handle, NativeDesktop.DisplayChangeMessage, 0, 0);
            PumpDispatcher();
            Assert.Equal(1, cancellations);
            tray.Menu.Items[tray.Menu.Items.Count - 1].PerformClick();
            Assert.True(exited);
        }

        using HotkeyWindow next = new(() => captures++, () => cancellations++);
        Assert.Equal(0, next.RegistrationError);
    });

    [Fact]
    public Task EscapeCancelsBothFrozenOverlaysAndReleasesTheirHandles() => StaThread.Run(() =>
    {
        PixelRect work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        CapturedFrame[] frames =
        [
            new(new(work.X, work.Y, 160, 120), new byte[160 * 120 * 4]),
            new(new(work.X + 160, work.Y, 160, 120), new byte[160 * 120 * 4])
        ];

        using var process = Process.GetCurrentProcess();
        CancelOverlays(frames);
        PumpDispatcher();
        LogResources(process);
        for (int round = 1; round <= 3; round++)
        {
            var elapsed = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++)
                CancelOverlays(frames);
            PumpDispatcher();
            log.WriteLine($"Round {round}, 30 two-overlay sessions: {elapsed.Elapsed.TotalMilliseconds:F1} ms.");
            LogResources(process);
        }
    });

    private void LogResources(Process process)
    {
        process.Refresh();
        log.WriteLine($"Process handles {process.HandleCount}, GDI {GetGuiResources(process.Handle, 0)}, " +
            $"USER {GetGuiResources(process.Handle, 1)}.");
    }

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint kind);

    private static void CancelOverlays(CapturedFrame[] frames)
    {
        OverlayWindow[] overlays;
        using (SelectionSession session = new(frames, frames.Select(FrameBitmap.Create).ToArray()))
        {
            var selection = session.Interact(Stopwatch.GetTimestamp());
            PumpDispatcher();
            overlays = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(source => source.Dispatcher == Dispatcher.CurrentDispatcher)
                .Select(source => source.RootVisual).OfType<OverlayWindow>().ToArray();
            Assert.Equal(2, overlays.Length);
            Assert.False(selection.IsCompleted);
            Assert.All(overlays, window => Assert.True(window.IsVisible));
            var source = PresentationSource.FromVisual(overlays[0])!;
            overlays[0].RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            });
            Assert.True(selection.IsCompletedSuccessfully);
        }

        Assert.All(overlays, window => Assert.Equal(nint.Zero, new WindowInteropHelper(window).Handle));
    }

    private static void PumpDispatcher() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint parameter, nint data);
}
