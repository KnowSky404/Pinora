using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

            // A new bitmap might already be black. Seed every byte to expose any holes left unwritten.
            Array.Fill(actual, (byte)0xCA);
            var seeded = new WriteableBitmap(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null);
            seeded.WritePixels(new Int32Rect(0, 0, area.Width, area.Height), actual, expected.Stride, 0);
            FrameBitmap.WriteDisplays(seeded, frames, area, default);
            seeded.CopyPixels(actual, expected.Stride, 0);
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
        Compare(new(-1, -1, 131079, 3), Display(new(2, 0, 3, 1), 6));
        Compare(new(-15, 2, 26, 14),
            Display(new(-18, 0, 7, 20), 7), Display(new(-10, 0, 30, 7), 8),
            Display(new(-7, 12, 22, 8), 9));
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
        if (Environment.GetEnvironmentVariable("PINORA_CROP_BENCHMARK") == "1")
            CompareLatency(frames, area);
    });

    private void CompareLatency(CapturedFrame[] frames, PixelRect area)
    {
        var original = new double[40];
        var current = new double[40];
        // Alternate the first path in each pair. Collect outside the timed section only.
        for (int i = -5; i < current.Length; i++)
        for (int pass = 0; pass < 2; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            bool tiled = ((i + pass) & 1) == 0;
            long start = Stopwatch.GetTimestamp();
            var bitmap = tiled ? FrameBitmap.Crop(frames, area) : FrameBitmap.Create(FrameCrop.Compose(frames, area));
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            GC.KeepAlive(bitmap);
            if (i >= 0) (tiled ? current : original)[i] = elapsed;
        }
        foreach (var (name, times) in new[] { ("compose", original), ("tiled", current) })
        {
            Array.Sort(times);
            log.WriteLine($"Dual 4K WPF {name} n={times.Length} median={(times[19] + times[20]) / 2:F3} ms p95={times[37]:F3} ms");
        }
    }
}
