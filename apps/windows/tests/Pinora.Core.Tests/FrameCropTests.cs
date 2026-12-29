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
    public void ReusedTilesMatchLastVisiblePixelAcrossRandomLayouts()
    {
        var random = new Random(2457);
        for (int sample = 0; sample < 300; sample++)
        {
            PixelRect Rectangle() => new(random.Next(-12, 6), random.Next(-12, 6),
                random.Next(1, 22), random.Next(1, 22));

            var region = Rectangle();
            var frames = new CapturedFrame[random.Next(1, 7)];
            for (int i = 0; i < frames.Length; i++)
            {
                var bounds = Rectangle();
                var pixels = new byte[CapturedFrame.ByteCount(bounds)];
                random.NextBytes(pixels);
                frames[i] = new(bounds, pixels);
            }

            var expected = new byte[CapturedFrame.ByteCount(region)];
            for (int y = 0; y < region.Height; y++)
            for (int x = 0; x < region.Width; x++)
            {
                PixelPoint point = new(region.X + x, region.Y + y);
                for (int i = frames.Length - 1; i >= 0; i--)
                {
                    var frame = frames[i];
                    if (!frame.Bounds.Contains(point)) continue;
                    int offset = (point.Y - frame.Bounds.Y) * frame.Stride + (point.X - frame.Bounds.X) * 4;
                    frame.Pixels.Span.Slice(offset, 4).CopyTo(expected.AsSpan((y * region.Width + x) * 4));
                    break;
                }
            }

            var buffer = new byte[expected.Length];
            buffer.AsSpan().Fill(0xff);
            FrameCrop.CopyRegion(frames, region, buffer);
            Assert.Equal(expected, buffer);
        }
    }

    [Fact]
    public void FourOverlappingEdgesLeaveOnlyTheCenterBlank()
    {
        static CapturedFrame Edge(PixelRect bounds, byte value) =>
            new(bounds, Enumerable.Repeat(value, CapturedFrame.ByteCount(bounds)).ToArray());

        var buffer = new byte[36];
        buffer.AsSpan().Fill(0xff);
        FrameCrop.CopyRegion([
            Edge(new(-1, -1, 1, 3), 1), Edge(new(1, -1, 1, 3), 2),
            Edge(new(-1, 1, 3, 1), 3), Edge(new(-1, -1, 3, 1), 4)
        ], new(-1, -1, 3, 3), buffer);

        byte[] expected = [4, 4, 4, 1, 0, 2, 3, 3, 3];
        Assert.Equal(expected.SelectMany(value => Enumerable.Repeat(value, 4)), buffer);
    }

    [Fact]
    public void ExtraWideRowCanBeCopiedInTilesAndReusedInAGap()
    {
        const int width = 131_072;
        var pixels = new byte[(width + 3) * 4];
        new Random(7).NextBytes(pixels);
        var frame = new CapturedFrame(new(-width, -1, width + 3, 1), pixels);
        var buffer = new byte[width * 4];
        FrameCrop.CopyRegion([frame], new(-width, -1, width, 1), buffer);
        Assert.True(pixels.AsSpan(0, buffer.Length).SequenceEqual(buffer));
        FrameCrop.CopyRegion([frame], new(0, -1, 3, 1), buffer.AsSpan(0, 12));
        Assert.True(pixels.AsSpan(buffer.Length, 12).SequenceEqual(buffer.AsSpan(0, 12)));
        Assert.True(pixels.AsSpan(12, buffer.Length - 12).SequenceEqual(buffer.AsSpan(12)));

        FrameCrop.CopyRegion([frame], new(-width, 0, width, 1), buffer);
        Assert.False(buffer.AsSpan().ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void InvalidTilesAreRejectedBeforeWriting()
    {
        var frame = new CapturedFrame(new(0, 0, 1, 1), new byte[4]);
        byte[] buffer = [1, 2, 3, 4, 5];
        Assert.Throws<ArgumentException>(() => FrameCrop.CopyRegion([frame], frame.Bounds, buffer.AsSpan(0, 3)));
        Assert.Throws<ArgumentException>(() => FrameCrop.CopyRegion([frame], frame.Bounds, buffer));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCrop.CopyRegion([frame], default, buffer));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FrameCrop.CopyRegion([frame], new(0, 0, 48_000_001, 1), buffer));
        Assert.Equal([1, 2, 3, 4, 5], buffer);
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
