using System.Diagnostics;
using System.Runtime.InteropServices;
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
    public async Task ReadOnlyViewSurvivesClosingTheWriterAndEncodingOnAnotherThread()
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
        CompareLatency(frames, area);
    });

    private void CompareLatency(CapturedFrame[] frames, PixelRect area)
    {
        string[] names = ["compose", "mapped3", "writable1", "writable3"];
        var data = new Dictionary<string, List<double>>();
        int stride = area.Width * 4;
        var output = new byte[CapturedFrame.ByteCount(area)];
        var expected = FrameCrop.Compose(frames, area);
        for (int i = -5; i < 40; i++)
        for (int pass = 0; pass < 4; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            int k = (i + pass + 8) % 4;
            var name = names[k];
            long start = Stopwatch.GetTimestamp();
            BitmapSource bitmap;
            if (k == 0) bitmap = FrameBitmap.Create(FrameCrop.Compose(frames, area));
            else if (k == 1) bitmap = FrameBitmap.Crop(frames, area);
            else
            {
                var target = new WriteableBitmap(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null);
                target.Lock();
                var address = target.BackBuffer;
                var pitch = target.BackBufferStride;
                if (pitch != stride || address == 0) throw new InvalidOperationException();
                long created = Stopwatch.GetTimestamp();
                int bands = k == 2 ? 1 : 3;
                void Copy(int band)
                {
                    int y = area.Height * band / bands;
                    int rows = area.Height * (band + 1) / bands - y;
                    var part = area with { Y = area.Y + y, Height = rows };
                    foreach (var (position, pixels) in FrameCrop.Segments(frames, part))
                    {
                        if (position < 0 || position > rows * stride - pixels.Length ||
                            !MemoryMarshal.TryGetArray(pixels, out var buffer))
                            throw new InvalidOperationException();
                        Marshal.Copy(buffer.Array!, buffer.Offset, address + y * pitch + position, buffer.Count);
                    }
                }
                try
                {
                    if (bands == 1) Copy(0);
                    else Parallel.For(0, bands, Copy);
                    target.AddDirtyRect(new(0, 0, area.Width, area.Height));
                }
                finally { target.Unlock(); }
                long written = Stopwatch.GetTimestamp();
                target.Freeze();
                bitmap = target;
                Record(name + " create", start, created);
                Record(name + " write", created, written);
            }
            long produced = Stopwatch.GetTimestamp();
            bitmap.CopyPixels(output, stride, 0);
            long read = Stopwatch.GetTimestamp();
            Record(name, start, produced);
            Record(name + " with first read", start, read);
            if (i < 0) Assert.True(expected.Pixels.Span.SequenceEqual(output));
            void Record(string key, long a, long b)
            {
                if (i < 0) return;
                if (!data.TryGetValue(key, out var samples)) data.Add(key, samples = new());
                samples.Add(Stopwatch.GetElapsedTime(a, b).TotalMilliseconds);
            }
        }
        log.WriteLine($"CPU count {Environment.ProcessorCount}");
        foreach (var (name, times) in data)
        {
            times.Sort();
            log.WriteLine($"Dual 4K WPF {name} n={times.Count} median={(times[19] + times[20]) / 2:F3} ms p95={times[37]:F3} ms");
        }
    }
}
