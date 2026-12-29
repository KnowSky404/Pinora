using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class WebpExportTests(ITestOutputHelper log)
{
    private static BitmapSource Source(PixelFormat format, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        new Random(481).NextBytes(pixels);
        if (format == PixelFormats.Pbgra32)
            for (int i = 0; i < pixels.Length; i += 4)
                for (int c = 0; c < 3; c++)
                    pixels[i + c] = (byte)(pixels[i + c] * pixels[i + 3] / 255);
        var bitmap = BitmapSource.Create(width, height, 96, 96, format, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static void WriteFull(Stream target, BitmapSource bitmap)
    {
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        var pixels = new byte[width * height * 4];
        var bgra = PixelFormats.Bgra32;
        var source = bitmap.Format == bgra ? bitmap : new FormatConvertedBitmap(bitmap, bgra, null, 0);
        source.CopyPixels(pixels, width * 4, 0);
        PreviousWebp.Write(target, width, height, pixels, default);
    }

    [Fact]
    public Task SavingStraightPremultipliedAndOpaqueImagesMatchesFullConversion() => StaThread.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "test.webp");
            foreach (var format in new[] { PixelFormats.Bgra32, PixelFormats.Pbgra32, PixelFormats.Bgr32 })
            {
                var bitmap = Source(format, 1024, 513);
                using var expected = new MemoryStream();
                WriteFull(expected, bitmap);
                CaptureOutput.Save(bitmap, new(path, Overwrite: true));
                Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected.ToArray()), format.ToString());
            }

            byte[] saved = File.ReadAllBytes(path);
            var wide = Source(PixelFormats.Bgr32, WebpLossless.MaxDimension + 1, 1);
            Assert.Throws<InvalidOperationException>(() => CaptureOutput.Save(wide, new(path, Overwrite: true)));
            Assert.Throws<OperationCanceledException>(() => CaptureOutput.Save(wide, new(path, Overwrite: true), token: new(true)));
            Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved));
            Assert.Single(folder.GetFiles());
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task FourKEncodingBoundsTheManagedPixelBuffer() => StaThread.Run(() =>
    {
        const int width = 3840, height = 2160;
        var bitmap = Source(PixelFormats.Bgr32, width, height);
        using var target = new MemoryStream(width * height * 4 + 1024);
        CaptureOutput.WriteWebp(target, Source(PixelFormats.Bgr32, 16, 16), default);
        target.SetLength(0);
        long start = GC.GetAllocatedBytesForCurrentThread();
        CaptureOutput.WriteWebp(target, bitmap, default);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        log.WriteLine($"4K WebP Bgr32 managed bytes excluding output: {allocated}");
        Assert.True(allocated < 2 * 1024 * 1024);
        if (Environment.GetEnvironmentVariable("PINORA_WEBP_BENCHMARK") == "1")
        {
            CompareLatency(target, bitmap);
            CompareLatency(target, Source(PixelFormats.Pbgra32, width, height));
        }
    });

    private void CompareLatency(MemoryStream target, BitmapSource bitmap)
    {
        var full = new double[40];
        var strips = new double[40];
        long fullBytes = 0, stripBytes = 0;
        for (int i = -5; i < full.Length; i++)
        for (int pass = 0; pass < 2; pass++)
        {
            bool baseline = ((i + pass) & 1) == 0;
            target.SetLength(0);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            if (baseline) WriteFull(target, bitmap);
            else CaptureOutput.WriteWebp(target, bitmap, default);
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (i < 0) continue;
            (baseline ? full : strips)[i] = elapsed;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (baseline) fullBytes += allocated;
            else stripBytes += allocated;
        }
        foreach (var (name, times, bytes) in new[] { ("full", full, fullBytes), ("strips", strips, stripBytes) })
        {
            Array.Sort(times);
            log.WriteLine($"4K WebP {bitmap.Format} {name} n={times.Length} median={(times[19] + times[20]) / 2:F3} ms p95={times[37]:F3} ms managed={bytes / times.Length} bytes");
        }
    }
}
