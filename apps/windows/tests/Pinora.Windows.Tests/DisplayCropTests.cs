using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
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

        // Entire rows between the displays must stay black.
        Compare(new(-512, -128, 1024, 401),
            Display(new(-540, -150, 1100, 150), 1),
            Display(new(-31, 160, 65, 140), 2),
            Display(new(-11, 241, 600, 31), 3));

        // One row alone exceeds the write block, with an overlap spanning the split.
        Compare(new(-1, -1, 131079, 3),
            Display(new(-2, -2, 131079, 4), 4),
            Display(new(131070, 0, 9, 2), 5));
        Compare(new(-1, -1, 131079, 3), Display(new(2, 0, 3, 1), 6));
        Compare(new(-15, 2, 26, 14),
            Display(new(-18, 0, 7, 20), 7), Display(new(-10, 0, 30, 7), 8),
            Display(new(-7, 12, 22, 8), 9));

        // Odd, unaligned bands with an overlap crossing the splits and a gap on the right.
        Compare(new(-1025, -1025, 2049, 2051),
            Display(new(-1080, -1090, 1111, 2100), 10), Display(new(-30, -900, 900, 2100), 11),
            Display(new(975, -500, 60, 1100), 12));
    });

    [Fact]
    public async Task FrozenCropSurvivesCollectionAndEncodingOnAnotherThread()
    {
        byte[] left = [10, 20, 30, 77, 40, 50, 60, 88];
        BitmapSource? image = null;
        await StaThread.Run(() =>
        {
            CapturedFrame[] frames = [new(new(-2, 0, 2, 1), left), new(new(1, 0, 1, 1), [70, 80, 90, 99])];
            image = FrameBitmap.Crop(frames, new(-2, 0, 4, 1));
            Array.Fill(left, (byte)0xCA);
        });
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await StaThread.Run(() =>
        {
            var pixels = new byte[16];
            image!.CopyPixels(pixels, 16, 0);
            Assert.Equal([10, 20, 30, 77, 40, 50, 60, 88, 0, 0, 0, 0, 70, 80, 90, 99], pixels);
            using var png = CaptureOutput.EncodeClipboardPng(image);
            var decoded = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 16, 0);
            Assert.Equal([10, 20, 30, 255, 40, 50, 60, 255, 0, 0, 0, 255, 70, 80, 90, 255], pixels);
        });
    }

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
    public Task InterruptedBandsNeverPublishAPartialImage() => StaThread.Run(() =>
    {
        // The last frame triggers the cross-screen path. The first is read inside the lock.
        CapturedFrame[] frames = [Display(new(-1, 0, 4, 8), 1), Display(new(6, 0, 8, 8), 2)];
        foreach (int size in new[] { 32, 2049 })
        {
            PixelRect area = new(-1, 0, size, size);
            using var cancel = new CancellationTokenSource();
            var cancelled = new InterruptingFrames(frames, cancel.Cancel);
            Assert.ThrowsAny<OperationCanceledException>(() => FrameBitmap.Crop(cancelled, area, cancel.Token));
            var failed = new InterruptingFrames(frames, () => throw new InvalidOperationException());
            Assert.Throws<InvalidOperationException>(() => FrameBitmap.Crop(failed, area));
        }
        Assert.True(FrameBitmap.Crop(frames, new(-1, 0, 12, 8)).IsFrozen);
    });

    private sealed class InterruptingFrames(CapturedFrame[] frames, Action interrupt)
        : List<CapturedFrame>(frames), IReadOnlyList<CapturedFrame>
    {
        CapturedFrame IReadOnlyList<CapturedFrame>.this[int index]
        {
            get
            {
                if (index == 0) interrupt();
                return this[index];
            }
        }
    }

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
        var originalRead = new double[40];
        var currentRead = new double[40];
        var output = new byte[CapturedFrame.ByteCount(area)];
        long allocated = 0;
        // Alternate the first path in each pair. Collect outside the timed section only.
        for (int i = -5; i < current.Length; i++)
        for (int pass = 0; pass < 2; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            bool direct = ((i + pass) & 1) == 0;
            long before = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            var bitmap = direct ? FrameBitmap.Crop(frames, area) : FrameBitmap.Create(FrameCrop.Compose(frames, area));
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bitmap.CopyPixels(output, area.Width * CapturedFrame.BytesPerPixel, 0);
            double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (i < 0) continue;
            (direct ? current : original)[i] = elapsed;
            (direct ? currentRead : originalRead)[i] = total;
            if (direct) allocated += GC.GetTotalAllocatedBytes(true) - before;
        }
        log.WriteLine($"CPU count {Environment.ProcessorCount}, direct + read process managed bytes/op {allocated / current.Length}");
        foreach (var (name, times) in new[] { ("compose", original), ("direct", current),
            ("compose + read", originalRead), ("direct + read", currentRead) })
        {
            Array.Sort(times);
            log.WriteLine($"Dual 4K WPF {name} n={times.Length} median={(times[19] + times[20]) / 2:F3} ms p95={times[37]:F3} ms");
        }
    }
}
