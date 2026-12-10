using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class FrameCropTests
{
    [Theory]
    [InlineData(-105, -22, 7, 3)]
    [InlineData(7, 3, -105, -22)]
    public void DragIncludesBothEndpointsInPhysicalSpace(int x1, int y1, int x2, int y2)
    {
        PixelRect rect = PixelRect.FromPointerDrag(new(x1, y1), new(x2, y2));

        Assert.Equal(new PixelRect(-105, -22, 113, 26), rect);
        Assert.True(rect.Contains(new(7, 3)));
        Assert.False(rect.Contains(new(8, 3)));
    }

    [Fact]
    public void ClickCapturesOnePixel()
    {
        PixelPoint point = new(-1, -1);
        Assert.Equal(new PixelRect(-1, -1, 1, 1), PixelRect.FromPointerDrag(point, point));
    }

    [Fact]
    public void CropRespectsOriginsStridesAndMonitorGaps()
    {
        CapturedFrame left = new(new(-3, -1, 2, 2),
            [1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 4, 0, 0, 0]);
        CapturedFrame right = new(new(0, 0, 2, 2),
            [5, 0, 0, 0, 6, 0, 0, 0, 7, 0, 0, 0, 8, 0, 0, 0]);

        CapturedFrame cropped = FrameCrop.Compose([left, right], new(-2, -1, 4, 3));

        Assert.Equal(16, cropped.Stride);
        Assert.Equal(
            [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
             4, 0, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 6, 0, 0, 0,
             0, 0, 0, 0, 0, 0, 0, 0, 7, 0, 0, 0, 8, 0, 0, 0],
            cropped.Pixels.ToArray());
    }

    [Fact]
    public void EmptyAndOversizedSelectionsAreRejected()
    {
        CapturedFrame frame = new(new(0, 0, 1, 1), new byte[4]);

        Assert.Throws<ArgumentException>(() => FrameCrop.Compose([frame], new(-1, -1, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCrop.Compose([frame], new(0, 0, 10_000, 10_000)));
    }

    [Fact]
    public void FramesRejectMismatchedBuffers()
    {
        Assert.Throws<ArgumentException>(() => new CapturedFrame(new(0, 0, 9, 9), new byte[80]));
    }

    [Fact]
    public void VirtualDesktopIncludesNegativeAndPositiveExtents()
    {
        PixelRect result = PixelRect.Enclose([new(-2560, -120, 2560, 1440), new(0, 0, 1920, 1080)]);
        Assert.Equal(new PixelRect(-2560, -120, 4480, 1440), result);
    }
}
