using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class DesktopCaptureTests
{
    [Fact]
    public Task GdiReadsTheColorOfAWindowAtItsPhysicalDesktopPosition() => StaThread.Run(() =>
    {
        MonitorInfo[] monitors = NativeDesktop.EnumerateMonitors();
        PixelRect work = monitors[0].WorkArea;
        PixelRect bounds = new(work.X + (work.Width - 96) / 2, work.Y + (work.Height - 96) / 2, 96, 96);
        Window probe = new()
        {
            Title = "Pinora capture test",
            Background = new SolidColorBrush(Color.FromRgb(23, 37, 211)),
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Opacity = 0
        };
        try
        {
            probe.Show();
            NativeDesktop.PlaceWindow(new WindowInteropHelper(probe).Handle, bounds);
            probe.Opacity = 1;
            probe.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            NativeDesktop.WaitForComposition();

            CapturedFrame[] frames = DesktopCapture.Freeze(monitors, CancellationToken.None);
            PixelRect sample = new(bounds.X + 48, bounds.Y + 48, 1, 1);
            CapturedFrame pixel = FrameCrop.Compose(frames, sample);

            Assert.Equal(monitors.Select(monitor => monitor.Bounds), frames.Select(frame => frame.Bounds));
            Assert.Equal(new byte[] { 211, 37, 23 }, pixel.Pixels.Span[..3].ToArray());
        }
        finally
        {
            probe.Close();
        }
    });
}
