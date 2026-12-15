using System.Windows;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class DisplayProjectionTests
{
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
