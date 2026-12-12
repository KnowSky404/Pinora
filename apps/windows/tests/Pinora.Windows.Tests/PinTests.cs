using System.Windows;
using System.Windows.Interop;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class PinTests
{
    [Fact]
    public Task TwelvePinsRestoreOnlyVisibleSurvivorsAndReleaseHandles() => StaThread.Run(() =>
    {
        PinWindows pins = new();
        var frame = new CapturedFrame(new(0, 0, 32, 16), new byte[32 * 16 * 4]);
        var source = FrameBitmap.Create(frame);
        var point = NativeDesktop.CursorPosition();
        try
        {
            for (int i = 0; i < 12; i++)
                pins.Add(source, point);
            Assert.Throws<InvalidOperationException>(() => pins.Add(source, point));
            var all = pins.HideForCapture();
            Assert.Equal(12, all.Length);
            Assert.All(all, pin => Assert.False(pin.IsVisible));
            pins.RestoreAfterCapture(all);
            all[0].Hide();
            var hidden = pins.HideForCapture();
            Assert.Equal(11, hidden.Length);
            hidden[0].Close();
            pins.RestoreAfterCapture(hidden);
            Assert.False(all[0].IsVisible);
            Assert.Equal(10, all.Count(pin => pin.IsVisible));
            pins.Gather(point);
            Assert.Equal(11, all.Count(pin => pin.IsVisible));
            pins.CloseAll();
            Assert.All(all, pin => Assert.Equal(nint.Zero, new WindowInteropHelper(pin).Handle));
            Assert.Empty(pins.HideForCapture());
        }
        finally
        {
            pins.CloseAll();
        }
    });

    [Fact]
    public Task TransformProducesFrozenBgraAndDoesNotMutateOriginal() => StaThread.Run(() =>
    {
        var bitmap = FrameBitmap.Create(new(new(0, 0, 2, 1), [1, 2, 3, 0, 4, 5, 6, 0]));
        var output = PinWindow.Transform(bitmap, new(1, false, false, true), default);
        Assert.True(output.IsFrozen);
        Assert.Equal(1, output.PixelWidth);
        Assert.Equal(2, output.PixelHeight);
        var data = new byte[8];
        output.CopyPixels(data, 4, 0);
        Assert.Equal(new byte[] { 254, 253, 252, 255, 251, 250, 249, 255 }, data);
        Assert.Equal(2, bitmap.PixelWidth);
    });
}
