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
