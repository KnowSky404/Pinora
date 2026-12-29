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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NestedThumbnailRestoresSizeAndZoomAtCurrentCorner(bool move) => WithPin((pin, source, pins) =>
    {
        pin.Wheel(120, ModifierKeys.None, default);
        var original = Bounds(pin);
        string zoom = $"{1.2:P0}";
        Assert.Contains(zoom, pin.Title);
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
