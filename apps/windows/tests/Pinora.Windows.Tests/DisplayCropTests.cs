using System.Windows;
using System.Windows.Media;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class DisplayCropTests(ITestOutputHelper log)
{
    private static CapturedFrame Display(PixelRect bounds, int seed)
    {
        var pixels = new byte[CapturedFrame.ByteCount(bounds)];
        new Random(seed).NextBytes(pixels);
        return new(bounds, pixels);
    }

    [Fact]
    public Task BlocksMatchCompositionAcrossGapsOverlapsAndPartialEdges() => StaThread.Run(() =>
    {
        static void Compare(PixelRect area, params CapturedFrame[] frames)
        {
            var expected = FrameCrop.Compose(frames, area);
            var crop = FrameBitmap.Crop(frames, area);
            Assert.True(crop.IsFrozen);
            Assert.Equal(PixelFormats.Bgr32, crop.Format);
            Assert.Equal((96d, 96d), (crop.DpiX, crop.DpiY));
            Assert.Equal((area.Width, area.Height), (crop.PixelWidth, crop.PixelHeight));
            var actual = new byte[expected.Pixels.Length];
            crop.CopyPixels(actual, expected.Stride, 0);
            Assert.True(expected.Pixels.Span.SequenceEqual(actual));
        }

        // At 1024 pixels per row, the second 512 KiB block is entirely empty.
        Compare(new(-512, -128, 1024, 401),
            Display(new(-540, -150, 1100, 150), 1),
            Display(new(-31, 160, 65, 140), 2),
            Display(new(-11, 241, 600, 31), 3));

        // One row alone exceeds the buffer, with an overlap spanning the split.
        Compare(new(-1, -1, 131079, 3),
            Display(new(-2, -2, 131079, 4), 4),
            Display(new(131070, 0, 9, 2), 5));
    });

    [Fact]
    public Task InvalidSelectionsAndCancelledCropsReturnNoImage() => StaThread.Run(() =>
    {
        CapturedFrame[] frames = [Display(new(-2, 0, 2, 2), 1), Display(new(1, 0, 2, 2), 2)];
        Assert.ThrowsAny<ArgumentException>(() => FrameBitmap.Crop(frames, new(1, 0, 0, 1)));
        Assert.Throws<ArgumentException>(() => FrameBitmap.Crop(frames, new(0, 0, 1, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameBitmap.Crop(frames, new(-2, 0, 8001, 6000)));

        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => FrameBitmap.Crop(frames, frames[0].Bounds, cancelled));
        Assert.Throws<OperationCanceledException>(() => FrameBitmap.Crop(frames, new(-2, 0, 5, 2), cancelled));
    });

    [Fact]
    public Task Dual4KCropAllocatesLessThanOneMiBOnTheCallingThread() => StaThread.Run(() =>
    {
        CapturedFrame[] frames = [Display(new(-3840, 0, 3840, 2160), 1), Display(new(0, 0, 3840, 2160), 2)];
        PixelRect warmup = new(-320, 0, 640, 400);
        _ = FrameBitmap.Create(FrameCrop.Compose(frames, warmup));
        _ = FrameBitmap.Crop(frames, warmup);

        PixelRect area = new(-3840, 0, 7680, 2160);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var baseline = FrameBitmap.Create(FrameCrop.Compose(frames, area));
        long middle = GC.GetAllocatedBytesForCurrentThread();
        var direct = FrameBitmap.Crop(frames, area);
        long end = GC.GetAllocatedBytesForCurrentThread();
        log.WriteLine($"Synthetic 2 × 3840 × 2160 BGRX, managed bytes: compose {middle - start}, direct {end - middle}");
        Assert.True(middle - start >= CapturedFrame.ByteCount(area));
        Assert.True(end - middle < 1024 * 1024);

        int stride = area.Width * CapturedFrame.BytesPerPixel;
        var expected = new byte[stride * 16];
        var actual = new byte[expected.Length];
        for (int y = 0; y < area.Height; y += 16)
        {
            var strip = new Int32Rect(0, y, area.Width, 16);
            baseline.CopyPixels(strip, expected, stride, 0);
            direct.CopyPixels(strip, actual, stride, 0);
            Assert.True(expected.AsSpan().SequenceEqual(actual), $"Pixels differ at strip y={y}");
        }
    });
}
