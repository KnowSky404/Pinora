using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinThumbnailPlacementTests
{
    [Fact]
    public Task WholeThumbnailNeverEnlargesASmallWindow() => WithPin((pin, _, _) =>
    {
        pin.Width = 48;
        pin.Height = 32;
        var small = Bounds(pin);
        pin.ToggleWholeThumbnail();
        var thumbnail = Bounds(pin);
        Assert.Contains(Ui.ThumbnailLabel, pin.Title);
        Assert.True(thumbnail.Width <= small.Width && thumbnail.Height <= small.Height);
        pin.ToggleWholeThumbnail();
        Assert.Equal(small, Bounds(pin));
        Assert.DoesNotContain(Ui.ThumbnailLabel, pin.Title);
    });

    [Fact]
    public Task FirstWheelStepScalesTheLockedThumbnailInsteadOfItsViewport() => WithPin((pin, _, _) =>
    {
        pin.ToggleLock(false);
        var original = Bounds(pin);
        pin.ToggleWholeThumbnail();
        Assert.Equal(original, Bounds(pin));
        var body = (Grid)((Grid)pin.Content).Children[0];
        var viewport = (ScrollViewer)body.Children[0];
        var image = (Image)viewport.Content;
        double width = image.ActualWidth;
        Assert.InRange(width, 63, 65);
        Assert.True(width < viewport.ActualWidth);
        pin.Wheel(120, ModifierKeys.None, default);
        Assert.Equal(original, Bounds(pin));
        Assert.InRange(image.ActualWidth, width * 1.2 - 1, width * 1.2 + 1);
    });

    [Theory]
    [InlineData(16000, 500, -120)]
    [InlineData(1, 1, 120)]
    public Task WheelDoesNotReverseWhenFitIsOutsideTheZoomRange(int width, int height, int outward) => StaThread.Run(() =>
    {
        var source = BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Gray8,
            null, new byte[width * height], width);
        source.Freeze();
        var pins = new PinWindows { Preferences = new() { PinLocked = true, PinThumbnailSize = 32 } };
        var pin = new PinWindow(source, pins, null, width * height);
        try
        {
            pin.Show();
            pin.ToggleWholeThumbnail();
            var original = Bounds(pin);
            var body = (Grid)((Grid)pin.Content).Children[0];
            var image = (Image)((ScrollViewer)body.Children[0]).Content;
            double start = image.ActualWidth;
            Assert.InRange(start, 31, 33);
            pin.Wheel(outward, ModifierKeys.None, default);
            Assert.Equal(original, Bounds(pin));
            Assert.Equal(start, image.ActualWidth);
            pin.Wheel(-outward, ModifierKeys.None, default);
            double expected = outward > 0 ? start / 1.2 : start * 1.2;
            Assert.Equal(original, Bounds(pin));
            Assert.InRange(image.ActualWidth, expected - 1, expected + 1);
        }
        finally { pin.Close(); }
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task NestedThumbnailRestoresSizeAndZoomAtCurrentCorner(bool move, bool startWhole) => WithPin((pin, source, pins) =>
    {
        pin.Wheel(120, ModifierKeys.None, default);
        var original = Bounds(pin);
        string zoom = $"{1.2:P0}";
        Assert.Contains(zoom, pin.Title);
        if (startWhole)
        {
            pin.ToggleWholeThumbnail();
            Assert.True(Bounds(pin).Width < original.Width);
        }
        var crop = PinRegion.Extract(source, new(40, 20, 128, 96));
        pin.ShowThumbnail(crop);
        var first = Bounds(pin);
        Assert.True(first.Width < original.Width);
        Assert.Equal((original.X, original.Y), (first.X, first.Y));
        if (move) first = Move(pin, first);

        var inner = PinRegion.Extract(crop, new(24, 16, 40, 64));
        pin.ShowThumbnail(inner);
        var current = Bounds(pin);
        Assert.Equal((first.X, first.Y), (current.X, current.Y));
        BitmapSource? sent = null;
        pins.Output = (_, image) => sent = image;
        pin.Send(CaptureAction.Ocr);
        Assert.Same(inner, sent);

        Restore(pin);
        Assert.Equal(move ? original with { X = current.X, Y = current.Y } : original, Bounds(pin));
        Assert.Contains(zoom, pin.Title);
        pin.Send(CaptureAction.Ocr);
        Assert.Same(source, sent);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LockPreservesWindowBoundsThroughRestore(bool lockBeforeCrop) => WithPin((pin, source, _) =>
    {
        if (lockBeforeCrop) pin.ToggleLock(false);
        var original = Bounds(pin);
        pin.ShowThumbnail(PinRegion.Extract(source, new(20, 10, 80, 100)));
        var thumbnail = Bounds(pin);
        if (lockBeforeCrop) Assert.Equal(original, thumbnail);
        else
        {
            Assert.NotEqual(original, thumbnail);
            Move(pin, thumbnail);
            pin.ToggleLock(false);
        }
        var locked = Bounds(pin);
        Assert.True(pin.PositionLocked);
        Restore(pin);
        Assert.Equal(locked, Bounds(pin));
        Assert.True(pin.PositionLocked);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MaximizingAThumbnailDoesNotReplaceTheNormalSize(bool startLocked) => WithPin((pin, source, _) =>
    {
        var original = Bounds(pin);
        var crop = PinRegion.Extract(source, new(40, 20, 128, 96));
        if (startLocked)
        {
            pin.WindowState = WindowState.Maximized;
            pin.ToggleLock(false);
            pin.ShowThumbnail(crop);
            Assert.Equal(WindowState.Maximized, pin.WindowState);
            pin.ToggleLock(false);
        }
        pin.ShowThumbnail(crop);
        Assert.True(Bounds(pin).Width < original.Width);
        pin.WindowState = WindowState.Maximized;
        Assert.True(pin.Activate());
        Restore(pin);
        Assert.Equal(WindowState.Maximized, pin.WindowState);
        pin.WindowState = WindowState.Normal;
        Assert.Equal(original, Bounds(pin));
    });

    [Fact]
    public Task LockedMaximizedThumbnailKeepsItsNormalSizeAfterUnlock() => WithPin((pin, source, _) =>
    {
        var original = Bounds(pin);
        pin.WindowState = WindowState.Maximized;
        pin.ToggleLock(false);
        pin.ShowThumbnail(PinRegion.Extract(source, new(40, 20, 128, 96)));
        pin.ToggleLock(false);
        pin.WindowState = WindowState.Normal;
        var moved = Move(pin, original with { Width = 130, Height = 80 });
        Assert.True(pin.Activate());
        Restore(pin);
        Assert.Equal(WindowState.Maximized, pin.WindowState);
        pin.WindowState = WindowState.Normal;
        Assert.Equal(original with { X = moved.X, Y = moved.Y }, Bounds(pin));
    });

    [Fact]
    public Task BackgroundRestoreKeepsFocusOnTheOtherWindow() => WithPin((pin, source, _) =>
    {
        var original = Bounds(pin);
        pin.WindowState = WindowState.Maximized;
        pin.ShowThumbnail(PinRegion.Extract(source, new(40, 20, 128, 96)));
        var other = new Window { Width = 180, Height = 120 };
        try
        {
            other.Show();
            Assert.True(other.Activate());
            Assert.False(pin.IsActive);
            Restore(pin);
            Assert.Equal(original, Bounds(pin));
            Assert.True(other.IsActive);
        }
        finally { other.Close(); }
    });

    private static Task WithPin(Action<PinWindow, BitmapSource, PinWindows> test) => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors().MaxBy(m => m.WorkArea.Area).WorkArea;
        var source = new Whiteboard(320, 200, false).Create();
        var pins = new PinWindows { Preferences = new() { PinActualSize = true, PinThumbnailSize = 64 } };
        var pin = new PinWindow(source, pins, null, 320 * 200);
        try
        {
            pin.Show();
            NativeDesktop.PlaceWindow(new WindowInteropHelper(pin).Handle,
                new(work.X + 32, work.Y + 32, 320, 200));
            var bounds = Bounds(pin);
            Assert.Equal(bounds, work.Intersect(bounds));
            test(pin, source, pins);
        }
        finally { pin.Close(); }
    });

    private static PixelRect Move(PinWindow pin, PixelRect bounds)
    {
        var target = bounds with { X = bounds.X + 41, Y = bounds.Y + 29 };
        NativeDesktop.PlaceWindow(new WindowInteropHelper(pin).Handle, target);
        Assert.Equal(target, Bounds(pin));
        return target;
    }

    private static PixelRect Bounds(PinWindow pin)
    {
        pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        return PinDesktop.Bounds(new WindowInteropHelper(pin).Handle)!.Value;
    }

    private static void Restore(PinWindow pin)
    {
        var restore = pin.ContextMenu!.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
            .Single(item => Equals(item.Header, Ui.RestoreFullPin));
        Assert.Equal(Visibility.Visible, restore.Visibility);
        restore.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(Visibility.Collapsed, restore.Visibility);
    }
}
