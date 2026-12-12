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

    [Fact]
    public void SharedEdgePixelAppearsOnOnlyOneDisplay()
    {
        PixelRect pixel = new(0, 0, 1, 1);
        Assert.True(DisplayProjection.ToLocalDips(new(0, -1080, 1920, 1080), pixel, new(1, 1)).IsEmpty);
        Assert.Equal(new Rect(0, 0, 0.5, 0.5),
            DisplayProjection.ToLocalDips(new(0, 0, 3840, 2160), pixel, new(2, 2)));
    }
}
