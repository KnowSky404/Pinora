using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinLifecycleTests
{
    private static BitmapSource Source() => FrameBitmap.Create(new(new(0, 0, 64, 48), new byte[64 * 48 * 4]));

    [Fact]
    public void RecoverOnlyWhenCaptionIsUnreachable()
    {
        PixelRect left = new(-1600, -100, 1600, 900), right = new(0, 0, 1280, 680);
        PixelRect pin = new(-900, 10, 320, 180);
        Assert.Equal(pin, PinWindows.RecoveryBounds(pin, [left, right], right));
        Assert.Equal(new(0, 10, 320, 180), PinWindows.RecoveryBounds(pin, [right], right));
        Assert.Equal(new(0, 0, 1280, 680), PinWindows.RecoveryBounds(new(10, -90, 1900, 900), [right], right));
        Assert.Equal(new(-320, 620, 320, 180), PinWindows.RecoveryBounds(new(500, 900, 320, 180), [left], left));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task MaximizedTopmostPinRestoresWithoutTakingFocus(bool tray, bool annotate) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var field = new TextBox();
        var other = new Window { Width = 180, Height = 100, Content = field };
        try
        {
            var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
            var point = new PixelPoint(work.X + 80, work.Y + 80);
            var pin = pins.Add(Source(), point);
            var handle = new WindowInteropHelper(pin).Handle;
            pin.WindowState = WindowState.Maximized;
            if (annotate) pin.EditPin();
            var toolbar = pin.OwnedWindows.OfType<EditorWindow>().SingleOrDefault();
            Assert.Equal(annotate, toolbar != null);
            var sibling = pins.Add(Source(), point);
            var siblingHandle = new WindowInteropHelper(sibling).Handle;
            other.Show();
            Assert.True(other.Activate());
            Assert.True(field.Focus());

            bool InFront()
            {
                pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var stack = PinDesktop.Stack();
                return stack[handle] < stack[siblingHandle];
            }

            bool above = InFront();
            var maximized = PinDesktop.Bounds(handle)!.Value;
            var normal = pin.RestoreBounds;
            bool activated = false;
            pin.Activated += (_, _) => activated = true;
            bool toolbarActivated = false;
            if (toolbar != null) toolbar.Activated += (_, _) => toolbarActivated = true;
            Window[] snapshot = [];
            if (tray) pins.HideAll();
            else snapshot = pins.HideForCapture();
            Assert.False(pin.IsVisible);
            Assert.False(sibling.IsVisible);
            if (toolbar != null) Assert.False(toolbar.IsVisible);
            if (tray) pins.ShowAll();
            else pins.RestoreAfterCapture(snapshot);

            bool restoredAbove = InFront();
            if (toolbar != null) Assert.True(toolbar.IsVisible);
            Assert.False(toolbarActivated);
            Assert.Equal(above, restoredAbove);
            Assert.True(pin.IsVisible && sibling.IsVisible);
            Assert.True(pin.Topmost);
            Assert.False(pin.ShowActivated);
            Assert.Equal(WindowState.Maximized, pin.WindowState);
            Assert.Equal(maximized, PinDesktop.Bounds(handle));
            Assert.Equal(normal, pin.RestoreBounds);
            Assert.False(activated);
            Assert.True(other.IsActive && field.IsKeyboardFocused);
            if (toolbar != null)
            {
                Assert.True(toolbar.Activate());
                Assert.True(toolbar.CopyCommand.Focus());
                Assert.True(toolbarActivated && toolbar.CopyCommand.IsKeyboardFocused);
            }
        }
        finally
        {
            pins.CloseAll();
            other.Close();
        }
    });

    [Fact]
    public Task SystemMaximizedPinCanBeFoundByNumberAndGroup() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(Source(), NativeDesktop.CursorPosition());
            SystemCommands.MaximizeWindow(pin);
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (pin.WindowState != WindowState.Maximized && timeout.Elapsed.TotalSeconds < 4)
                pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(WindowState.Maximized, pin.WindowState);

            pins.Isolate(2);
            Assert.False(pin.IsVisible);
            pins.Isolate(1);
            Assert.True(pin.IsVisible);
            Assert.Equal(WindowState.Maximized, pin.WindowState);

            pins.HideAll();
            pins.Recover(pin.Id);
            Assert.True(pin.IsVisible);
            Assert.Equal(WindowState.Maximized, pin.WindowState);
            Assert.False(pin.ShowActivated);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public void FullPinKeepsMovedOriginAndOriginalPixelsWhileCaptionIsReachable()
    {
        MonitorInfo left = new(1, new(-1280, -200, 1280, 800), new(-1280, -200, 1280, 760));
        MonitorInfo right = new(2, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040));
        PixelRect original = new(100, 200, 620, 320);
        PixelRect Restore(int x, int y) => PinWindows.FullPinBounds(new(x, y, 160, 120), original, [left, right]);

        Assert.Equal(new(-900, -120, 620, 320), Restore(-900, -120));
        Assert.Equal(new(1856, 1024, 620, 320), Restore(1856, 1024)); // Exactly 64 × 16 reachable.
        Assert.Equal(new(1300, 720, 620, 320), Restore(1857, 1024));
    }

    [Fact]
    public void FullPinFitsWorkAreaOfLargestThumbnailOverlapOrFirstRemainingDisplay()
    {
        MonitorInfo right = new(1, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040));
        MonitorInfo left = new(2, new(-1280, 0, 1280, 800), new(-1280, 48, 1280, 752));
        PixelRect thumbnail = new(-100, -32, 160, 120);
        PixelRect original = new(400, 120, 620, 320);

        // The thumbnail mostly covers the left display, but the full pin would mostly cover the right.
        Assert.Equal(new(-620, 48, 620, 320), PinWindows.FullPinBounds(thumbnail, original, [right, left]));

        PixelRect large = new(-2300, 0, 2200, 1200);
        Assert.Equal(new(-2100, 50, 2200, 1200), PinWindows.FullPinBounds(new(-2100, 50, 160, 120), large, [right, left]));
        Assert.Equal(right.WorkArea, PinWindows.FullPinBounds(new(-2100, -300, 160, 120), large, [right, left]));
    }

    [Fact]
    public Task EmptyAndSinglePinCapturesOnlyRestoreTheVisibleSnapshot() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            Assert.Empty(pins.HideForCapture());
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++) pins.HideForCapture();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.InRange(bytes, 0, 64 * 256);

            var pin = pins.Add(Source(), NativeDesktop.CursorPosition());
            pin.ToggleLock(false);
            var snapshot = pins.HideForCapture();
            Assert.Same(pin, Assert.Single(snapshot));
            Assert.False(pin.IsVisible);
            Assert.Empty(pins.HideForCapture());
            pins.RestoreAfterCapture(snapshot);
            Assert.True(pin.IsVisible);
            Assert.True(pin.PositionLocked);
            pins.HideAll();
            Assert.Empty(pins.HideForCapture());
            pins.ShowAll();
            Assert.True(pin.IsVisible);
            snapshot = pins.HideForCapture();
            pin.Close();
            pins.RestoreAfterCapture(snapshot);
            Assert.Empty(pins.Entries());
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task TrayHidePreservesStackAcrossCaptureAndIndividualRecovery() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var first = pins.Add(Source(), point);
            var second = pins.Add(Source(), point);
            var third = pins.Add(Source(), point);
            first.Activate();
            var stack = PinDesktop.Stack();
            var expected = new[] { first, second, third }.OrderByDescending(p => stack[new WindowInteropHelper(p).Handle]).ToArray();
            pins.HideAll();
            pins.HideAll();
            pins.Recover(expected[0].Id);
            var visible = pins.HideForCapture();
            Assert.Same(expected[0], Assert.Single(visible));
            pins.RestoreAfterCapture(visible);
            expected[1].Close();
            pins.ShowAll();
            Assert.Equal(new Window[] { expected[0], expected[2] }, pins.HideForCapture());
        }
        finally { pins.CloseAll(); }
    });

    private static Animation TwoFrames()
    {
        var step = new GifStep(new(0, 0, 64, 48), 100, 0, false);
        var plan = new GifPlan(64, 48, 0, [step, step], 0, 0, false);
        return new Animation([Source(), Source()], plan, []);
    }

    [Fact]
    public Task MinimizeAndHideSuspendTimerWithoutLosingManualPause() => StaThread.Run(() =>
    {
        var player = new PinPlayback(TwoFrames(), new Image());
        var pin = new PinWindow(player.Source.Frames[0], new PinWindows(), null, 3072);
        player.Attach(pin);
        try
        {
            pin.Show();
            Assert.True(player.Scheduled);
            pin.WindowState = WindowState.Minimized;
            Assert.False(player.Scheduled);
            player.Hold(true);
            player.Hold(false);
            Assert.False(player.Scheduled);
            pin.WindowState = WindowState.Normal;
            Assert.True(player.Scheduled);
            player.Hold(true);
            pin.Hide();
            player.Hold(false);
            Assert.False(player.Scheduled);
            player.Hold(true);
            pin.Show();
            Assert.False(player.Scheduled);
            player.Step(1);
            player.Hold(false);
            Assert.False(player.Scheduled);
            pin.Hide();
            pin.Show();
            Assert.True(player.Paused);
            Assert.False(player.Scheduled);
            Assert.Equal(1, player.Frame);
            player.Toggle();
            Assert.True(player.Scheduled);
            player.Hold(true);
        }
        finally { pin.Close(); }
        player.Hold(false);
        Assert.False(player.Scheduled);
    });

    [Fact]
    public Task MenuHoldPreservesPlaybackRateAndEndUntilExplicitReplay() => StaThread.Run(() =>
    {
        var animation = TwoFrames();
        var image = new Image { Source = animation.Frames[0] };
        var player = new PinPlayback(animation, image);
        var pin = new PinWindow(animation.Frames[0], new PinWindows(), null, 3072);
        player.Attach(pin);
        try
        {
            pin.Show();
            player.Hold(true);
            Assert.False(player.Scheduled);
            player.Speed(2);
            Assert.Same(animation, player.Source);
            Assert.False(player.Paused);
            Assert.False(player.Scheduled);
            player.Hold(false);
            Assert.Equal(2, player.Rate);
            Assert.True(player.Scheduled);

            var timeout = DateTime.UtcNow.AddSeconds(5);
            while (!player.Finished && DateTime.UtcNow < timeout)
                pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(player.Finished);
            player.Hold(true);
            player.Hold(false);
            Assert.True(player.Finished);
            Assert.False(player.Scheduled);
            Assert.Same(animation.Frames[1], image.Source);

            player.Hold(true);
            player.Toggle();
            Assert.False(player.Finished);
            Assert.Same(animation.Frames[0], image.Source);
            Assert.False(player.Scheduled);
            player.Hold(false);
            Assert.True(player.Scheduled);
            player.Hold(true);
            player.Detach();
            player.Hold(false);
            Assert.False(player.Scheduled);
        }
        finally { pin.Close(); }
    });

    [Fact]
    public Task MovingTheOnlyFocusedPinDoesNotBlockTheNextFocusSession() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var cursor = NativeDesktop.CursorPosition();
            var moved = pins.Add(Source(), cursor);
            moved.Selected = true;
            pins.FocusSelected(1);
            moved.MoveTo(2);
            moved.Close();
            var first = pins.Add(Source(), cursor);
            var second = pins.Add(Source(), cursor);
            first.Selected = true;
            pins.FocusSelected(1);
            Assert.False(second.IsVisible);
            pins.RestoreGroup(1);
            Assert.True(second.IsVisible);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task RepeatedBatchesReleaseSlotsAndIgnoreClosedCaptureSnapshots() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        long budget = pins.Available;
        var source = Source();
        var point = NativeDesktop.CursorPosition();
        try
        {
            for (int batch = 0; batch < 10; batch++)
            {
                for (int i = 0; i < 12; i++) pins.Add(source, point);
                Assert.Equal(0, pins.Available);
                Assert.Throws<InvalidOperationException>(() => pins.Add(source, point));
                var snapshot = pins.HideForCapture();
                Assert.Equal(12, snapshot.Length);
                pins.CloseAll();
                pins.RestoreAfterCapture(snapshot);
                Assert.Empty(pins.Entries());
                Assert.Equal(budget, pins.Available);
                Assert.All(snapshot, window => Assert.Equal(IntPtr.Zero, new WindowInteropHelper(window).Handle));
            }
        }
        finally { pins.CloseAll(); }
    });
}
