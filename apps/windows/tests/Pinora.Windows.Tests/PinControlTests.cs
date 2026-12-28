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
            Assert.Equal(0, pins.ClickThroughCount);
            first.EnableThrough();
            other.EnableThrough();
            Assert.Equal(2, pins.ClickThroughCount);
            pins.HideForCapture();
            var entries = pins.Entries();
            Assert.Equal(new[] { 1, 2 }, entries.Select(e => e.Number));
            pins.Recover(entries[0].Id);
            Assert.True(first.IsVisible);
            Assert.True(first.PositionLocked);
            Assert.False(PinDesktop.Through(hwnd));
            Assert.Equal(1, pins.ClickThroughCount);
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
    public Task ReopenNewestFirstAndTrimOnSettingsChange() => StaThread.Run(() =>
    {
        var pins = new PinWindows { Remember = true, Preferences = new()
        {
            RecoverableClosedPins = 3, PinBorderWidth = 5, PinBorderDashed = true, PinBorderColor = "#123456"
        } };
        try
        {
            var point = NativeDesktop.CursorPosition();
            var image = new Whiteboard(64, 48, false).Create();
            foreach (string text in new[] { "A", "B", "C", "D" })
                pins.Add(image, point, text: text).Close();
            pins.Preferences = pins.Preferences with { RecoverableClosedPins = 2 };
            foreach (string expected in new[] { "D", "C" })
            {
                pins.Reopen();
                var pin = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
                Assert.Equal(expected, pin.Snapshot().Text);
                var grid = Assert.IsType<System.Windows.Controls.Grid>(pin.Content);
                var border = Assert.IsType<System.Windows.Shapes.Rectangle>(grid.Children[1]);
                Assert.Equal(5d, border.StrokeThickness * System.Windows.Media.VisualTreeHelper.GetDpi(pin).DpiScaleX, 5);
                Assert.Equal("#FF123456", border.Stroke.ToString());
                Assert.Equal(2, border.StrokeDashArray.Count);
                Assert.False(border.IsHitTestVisible);
            }
            Assert.Throws<InvalidOperationException>(pins.Reopen);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public void ThumbnailPreservesAspectAndToolbarStaysOnScreen()
    {
        Assert.Equal(new Size(164, 84), PinWindow.ThumbnailBounds(400, 200, 160, 2));
        Assert.Equal(new Size(84, 164), PinWindow.ThumbnailBounds(200, 400, 160, 2));
        var area = new Rect(120, 30, 400, 90);
        Assert.Equal(120, OverlayWindow.ToolbarLeft(area, 150, 800, true));
        Assert.Equal(370, OverlayWindow.ToolbarLeft(area, 150, 800, false));
        Assert.Equal(0, OverlayWindow.ToolbarLeft(area, 600, 800, false));
        Assert.Equal(50, OverlayWindow.ToolbarLeft(area, 150, 200, true));
    }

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
            using var tray = new TrayIcon(() => { }, () => { }, 0,
                hidePins: () => { }, showPins: () => { }, gather: () => { },
                recover: pins.RecoverClicks, clickThroughCount: () => pins.ClickThroughCount);
            tray.Menu.Show(new System.Drawing.Point(point.X, point.Y));
            var restore = tray.Menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                .Single(item => item.AccessibleName?.StartsWith(Pinora.App.Ui.RestoreMouseInteraction, StringComparison.Ordinal) == true);
            Assert.True(restore.Available);
            restore.PerformClick();
            tray.Menu.Close();
            Assert.False(PinDesktop.Through(hwnd));
            tray.Menu.Show(new System.Drawing.Point(point.X, point.Y));
            Assert.False(restore.Available);
            tray.Menu.Close();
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
