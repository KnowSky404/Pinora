using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Windows.Interop;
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
        var data = new Dictionary<string, List<double>>();
        int stride = area.Width * 4, length = area.Height * stride;
        // Compare identical frames in alternating order. GC is outside the timed regions.
        for (int i = -5; i < 40; i++)
        for (int pass = 0; pass < 4; pass++)
        {
            int count = (i + pass + 8) % 4;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            long start = Stopwatch.GetTimestamp();
            string name = count == 0 ? "compose" : $"bands{count}";
            BitmapSource bitmap;
            if (count == 0)
            {
                var frame = FrameCrop.Compose(frames, area);
                long written = Stopwatch.GetTimestamp();
                bitmap = FrameBitmap.Create(frame);
                Record(name + " copy", start, written);
            }
            else
            {
                using var section = MemoryMappedFile.CreateNew(null, length);
                long opened = Stopwatch.GetTimestamp();
                long written = 0;
                void Draw(int b)
                {
                    int row = area.Height * b / count;
                    int rows = area.Height * (b + 1) / count - row;
                    var part = area with { Y = area.Y + row, Height = rows };
                    using var view = section.CreateViewStream(row * stride, rows * stride, MemoryMappedFileAccess.Write);
                    foreach (var (offset, pixels) in FrameCrop.Segments(frames, part))
                    {
                        if (!MemoryMarshal.TryGetArray(pixels, out var buffer)) throw new InvalidOperationException();
                        view.Position = offset;
                        for (int k = 0; k < buffer.Count; k += 524288)
                            view.Write(buffer.Array!, buffer.Offset + k, Math.Min(524288, buffer.Count - k));
                    }
                    if (count == 1) written = Stopwatch.GetTimestamp();
                }
                if (count == 1) Draw(0);
                else Parallel.For(0, count, Draw);
                long closed = Stopwatch.GetTimestamp();
                bitmap = Imaging.CreateBitmapSourceFromMemorySection(section.SafeMemoryMappedFileHandle.DangerousGetHandle(),
                    area.Width, area.Height, PixelFormats.Bgr32, stride, 0);
                bitmap.Freeze();
                if (count == 1)
                {
                    Record(name + " create", start, opened);
                    Record(name + " write", opened, written);
                    Record(name + " close", written, closed);
                }
                Record(name + " WIC", closed, Stopwatch.GetTimestamp());
            }
            long finish = Stopwatch.GetTimestamp();
            Record(name, start, finish);
            var bytes = new byte[area.Width * 4 * 16];
            long read = Stopwatch.GetTimestamp();
            for (int y = 0; y < area.Height; y += 16)
                bitmap.CopyPixels(new Int32Rect(0, y, area.Width, 16), bytes, stride, 0);
            Record(name + " read", read, Stopwatch.GetTimestamp());
            if (i == -5)
            {
                var all = new byte[length];
                bitmap.CopyPixels(all, stride, 0);
                Assert.True(FrameCrop.Compose(frames, area).Pixels.Span.SequenceEqual(all));
            }
            void Record(string key, long a, long b)
            {
                if (i < 0) return;
                if (!data.TryGetValue(key, out var list)) data.Add(key, list = new());
                list.Add(Stopwatch.GetElapsedTime(a, b).TotalMilliseconds);
            }
        }
        log.WriteLine($"CPU count {Environment.ProcessorCount}");
        foreach (var (name, samples) in data)
        {
            samples.Sort();
            log.WriteLine($"Dual 4K WPF {name} n={samples.Count} median={(samples[19] + samples[20]) / 2:F3} ms p95={samples[37]:F3} ms");
        }
    }
}
