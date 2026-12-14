using System.Windows;
using System.Windows.Input;
using Pinora.App.Workflows;
using System.Windows.Interop;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinControlTests
{
    [Fact]
    public Task RecoverOneHiddenLockedPinWithoutChangingOtherPins() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var source = FrameBitmap.Create(new(new(0, 0, 64, 48), new byte[64 * 48 * 4]));
            pins.Add(source, point);
            pins.Add(source, point);
            var windows = pins.HideForCapture().Cast<PinWindow>().OrderBy(p => p.Number).ToArray();
            pins.RestoreAfterCapture(windows);
            var first = windows[0];
            var other = windows[1];
            first.ToggleLock();
            Assert.True(first.PositionLocked);
            Assert.Equal(ResizeMode.NoResize, first.ResizeMode);
            var hwnd = new WindowInteropHelper(first).Handle;
            first.EnableThrough();
            other.EnableThrough();
            pins.HideForCapture();
            var entries = pins.Entries();
            Assert.Equal(new[] { 1, 2 }, entries.Select(e => e.Number));
            pins.Recover(entries[0].Id);
            Assert.True(first.IsVisible);
            Assert.True(first.PositionLocked);
            Assert.False(PinDesktop.Through(hwnd));
            Assert.False(other.IsVisible);
            Assert.True(PinDesktop.Through(new WindowInteropHelper(other).Handle));
            first.ToggleLock();
            Assert.Equal(ResizeMode.CanResize, first.ResizeMode);
            first.Close();
            pins.Add(source, point);
            var replacement = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
            Assert.Equal(1, replacement.Number);
            pins.Recover(entries[0].Id);
            Assert.False(replacement.IsVisible);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task WheelSeparatesGifSpeedZoomAndOpacity() => StaThread.Run(() =>
    {
        var source = FrameBitmap.Create(new(new(0, 0, 64, 48), new byte[64 * 48 * 4]));
        var step = new GifStep(new(0, 0, 64, 48), 100, 0, false);
        var plan = new GifPlan(64, 48, 0, [step, step], 0, 0, false);
        var pin = new PinWindow(source, new PinWindows(), new Animation([source, source], plan, []), 6144);
        try
        {
            pin.Show();
            pin.UpdateLayout();
            pin.Wheel(-120, ModifierKeys.Control, default);
            Assert.Equal(.95, pin.Opacity, 4);
            for (int i = 0; i < 25; i++) pin.Wheel(-120, ModifierKeys.Control, default);
            Assert.Equal(.2, pin.Opacity, 4);
            for (int i = 0; i < 25; i++) pin.Wheel(120, ModifierKeys.Control, default);
            Assert.Equal(1, pin.Opacity);
            pin.Wheel(120, ModifierKeys.None, default);
            Assert.Contains($"{1.25:0.##}×", pin.Title);
            var before = pin.Title;
            pin.Wheel(120, ModifierKeys.Shift, new(50, 30));
            Assert.NotEqual(before, pin.Title);
            Assert.Contains($"{1.25:0.##}×", pin.Title);
        }
        finally { pin.Close(); }
    });

    [Fact]
    public Task CropRetainsOnlySelectedBgra() => StaThread.Run(() =>
    {
        var source = FrameBitmap.Create(new(new(-1, 0, 3, 1), [1,2,3,0,4,5,6,0,7,8,9,0]));
        var region = PinRegion.Extract(source, new(1, 0, 1, 1));
        Assert.True(region.IsFrozen);
        Assert.Equal(1, region.PixelWidth);
        byte[] data = new byte[4];
        region.CopyPixels(data, 4, 0);
        Assert.Equal(new byte[] {4,5,6,255}, data);
        var dialog = new PinRegion(region);
        dialog.Show();
        dialog.Close();
    });

    [Fact]
    public Task ReopenIsExplicitAndMousePassThroughHasAnEscape() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var item = TextPin.Create("#fff", pins.Available);
            pins.Add(item.Image, point, text: item.Text, color: item.Color);
            var pin = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
            pin.Close();
            Assert.Throws<InvalidOperationException>(pins.Reopen);
            pins.Remember = true;
            pins.Add(item.Image, point, text: item.Text, color: item.Color);
            pin = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
            pins.RestoreAfterCapture([pin]);
            var hwnd = new WindowInteropHelper(pin).Handle;
            pin.EnableThrough();
            Assert.True(PinDesktop.Through(hwnd));
            pins.RecoverClicks();
            Assert.False(PinDesktop.Through(hwnd));
            pin.Close();
            pins.Reopen();
            var restored = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
            Assert.Equal("#fff", restored.Snapshot().Text);
            Assert.Equal(item.Color, restored.Snapshot().Color);
            restored.Close();
            pins.Remember = false;
            Assert.Throws<InvalidOperationException>(pins.Reopen);
        }
        finally { pins.CloseAll(); }
    });
}
