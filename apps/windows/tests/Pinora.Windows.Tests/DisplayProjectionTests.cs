using System.Windows;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class DisplayProjectionTests
{
    [Theory]
    [InlineData(1.0, 1.5)]
    [InlineData(1.5, 2.0)]
    [InlineData(2.0, 1.0)]
    public void ReverseSelectionPreservesSeamPixelsAndSourceColors(double leftScale, double rightScale)
    {
        static CapturedFrame Grid(int x)
        {
            var bytes = new byte[8 * 6 * 4];
            for (int row = 0; row < 6; row++)
            for (int column = 0; column < 8; column++)
            {
                int offset = (row * 8 + column) * 4;
                bytes[offset] = 42;
                bytes[offset + 1] = (byte)row;
                bytes[offset + 2] = (byte)(x + column + 8);
            }
            return new CapturedFrame(new(x, -3, 8, 6), bytes);
        }

        var left = Grid(-8);
        var right = Grid(0);
        var area = PixelRect.FromPointerDrag(new(3, 1), new(-3, -2));
        var crop = FrameCrop.Compose([left, right], area);
        var a = DisplayProjection.ToLocalDips(left.Bounds, area, new(leftScale, leftScale));
        var b = DisplayProjection.ToLocalDips(right.Bounds, area, new(rightScale, rightScale));
        Assert.Equal(7, a.Width * leftScale + b.Width * rightScale, 6);
        Assert.Equal(new PixelRect(-3, -2, 7, 4), crop.Bounds);
        for (int y = -2; y <= 1; y++)
        for (int x = -3; x <= 3; x++)
            Assert.Equal(new PixelColor((byte)(x + 8), (byte)(y + 3), 42), PixelColor.Read(crop, new(x, y)));
        Assert.Null(PixelColor.Read(crop, new(4, 1)));
    }

    [Theory]
    [InlineData(1.0, 6)]
    [InlineData(1.5, 4)]
    [InlineData(2.0, 3)]
    public void CrossScreenDragIsClippedBeforeScaling(double scale, double size)
    {
        PixelRect left = new(-1920, -120, 1920, 1080);
        PixelRect right = new(0, 0, 2560, 1440);
        PixelRect drag = PixelRect.FromPointerDrag(new(5, 5), new(-6, 0));

        Rect first = DisplayProjection.ToLocalDips(left, drag, new(scale, scale));
        Rect second = DisplayProjection.ToLocalDips(right, drag, new(1, 1));

        Assert.Equal(new Rect(1914 / scale, 120 / scale, size, size), first);
        Assert.Equal(new Rect(0, 0, 6, 6), second);
        Assert.Equal(12, first.Width * scale + second.Width);
    }

    [Theory]
    [InlineData(1.25, 1.5)]
    [InlineData(1.75, 2.0)]
    [InlineData(2.0, 1.0)]
    public void ThinMonitorSliverDoesNotMoveTheHorizontalOutline(double leftScale, double rightScale)
    {
        PixelRect left = new(-1920, -120, 1920, 1080), right = new(0, 0, 2560, 1440);
        PixelRect drag = new(-1, 17, 301, 85);
        var edge = DisplayProjection.Outline(left, drag, new(leftScale, leftScale), 2);
        Assert.Equal(137 / leftScale + 1, edge.Top, 6);
        Assert.True(edge.Right > left.Width / leftScale);
        var second = DisplayProjection.Outline(right, drag, new(rightScale, rightScale), 2);
        Assert.Equal(17 / rightScale + 1, second.Top, 6);
        Assert.Equal(300, (second.Right + 1) * rightScale, 6);
        var a = DisplayProjection.ToLocalDips(left, drag, new(leftScale,leftScale));
        var b = DisplayProjection.ToLocalDips(right, drag, new(rightScale,rightScale));
        Assert.Equal(drag.Width, a.Width * leftScale + b.Width * rightScale, 6);
    }

    [Fact]
    public void SharedEdgePixelAppearsOnOnlyOneDisplay()
    {
        PixelRect pixel = new(0, 0, 1, 1);
        Assert.True(DisplayProjection.ToLocalDips(new(0, -1080, 1920, 1080), pixel, new(1, 1)).IsEmpty);
        Assert.Equal(new Rect(0, 0, 0.5, 0.5),
            DisplayProjection.ToLocalDips(new(0, 0, 3840, 2160), pixel, new(2, 2)));
    }
}
