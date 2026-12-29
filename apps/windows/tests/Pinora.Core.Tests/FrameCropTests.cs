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

    private static CapturedFrame Display(PixelRect bounds) => new(bounds, new byte[CapturedFrame.ByteCount(bounds)]);

    [Theory]
    [InlineData(-2, -2)]
    [InlineData(int.MinValue, int.MaxValue - 4)]
    [InlineData(int.MaxValue - 6, int.MinValue)]
    public void PossibleGapsTrimsCoveredEdgesWithoutDiscardingHoles(int x, int y)
    {
        PixelRect area = new(x, y, 6, 4);
        var left = Display(new(x, y, 3, 4));
        var right = Display(new(x + 4, y, 2, 4));
        var middle = Display(new(x + 2, y, 2, 4));
        var top = Display(new(x, y, 6, 1));
        var bottom = Display(new(x, y + 2, 6, 2));

        Assert.Equal(default, FrameCrop.PossibleGaps([left], default));
        Assert.Equal(area, FrameCrop.PossibleGaps([], area));
        Assert.Equal(area, FrameCrop.PossibleGaps([middle], area));
        Assert.Equal(left.Bounds, FrameCrop.PossibleGaps([right], left.Bounds));
        Assert.Equal(new(x + 3, y, 1, 4), FrameCrop.PossibleGaps([left, right], area));
        Assert.Equal(new(x + 3, y + 1, 1, 1), FrameCrop.PossibleGaps([left, right, bottom, top], area));
        Assert.Equal(default, FrameCrop.PossibleGaps([left, Display(new(x + 3, y, 3, 4))], area));
        Assert.True(FrameCrop.PossibleGaps([left, middle, right], area).IsEmpty);
        Assert.True(FrameCrop.PossibleGaps([middle, Display(area)], area).IsEmpty);
    }

    [Fact]
    public void PossibleGapsContainsEveryUncoveredPixelAcrossRandomLayouts()
    {
        var random = new Random(2457);
        PixelRect Rectangle() => new(random.Next(-12, 6), random.Next(-12, 6),
            random.Next(1, 22), random.Next(1, 22));

        for (int sample = 0; sample < 300; sample++)
        {
            var area = Rectangle();
            var frames = Enumerable.Range(0, random.Next(1, 7)).Select(_ => Display(Rectangle())).ToArray();
            var gaps = FrameCrop.PossibleGaps(frames, area);
            Assert.Equal(gaps, gaps.Intersect(area));
            for (int y = area.Y; y < area.Bottom; y++)
            for (int x = area.X; x < area.Right; x++)
            {
                PixelPoint point = new(x, y);
                if (!frames.Any(frame => frame.Bounds.Contains(point)))
                    Assert.True(gaps.Contains(point));
            }
        }
    }

    [Fact]
    public void FullDisplayReuseRespectsLayerOrderAndPartialCropsHaveOwnedStorage()
    {
        var screen = new CapturedFrame(new(-1, -1, 1, 3), [1, 2, 3, 0, 4, 5, 6, 0, 7, 8, 9, 0]);
        var other = new CapturedFrame(new(0, 0, 1, 1), [10, 20, 30, 0]);
        var overlay = new CapturedFrame(new(-1, 0, 1, 1), [11, 22, 33, 0]);
        Assert.Same(screen, FrameCrop.Compose([screen, other], screen.Bounds));
        Assert.Same(screen, FrameCrop.Compose([overlay, screen], screen.Bounds));
        var layered = FrameCrop.Compose([screen, overlay], screen.Bounds);
        Assert.NotSame(screen, layered);
        Assert.Equal(11, layered.Pixels.Span[4]);
        Assert.Equal(4, screen.Pixels.Span[4]);
        var part = FrameCrop.Compose([screen], new(-1, 0, 1, 2));
        Assert.Equal([4, 5, 6, 0, 7, 8, 9, 0], part.Pixels.ToArray());
        Assert.False(part.Pixels.Equals(screen.Pixels[4..]));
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
