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
        WebpLossless.Write(target, width, height, pixels, default);
    }

    [Fact]
    public Task CancellationReadingTheNextStripKeepsThePreviousFile() => StaThread.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "old.webp");
            File.WriteAllText(path, "previous");
            using var lifetime = new CancellationTokenSource();
            var source = new CancellingBitmap(lifetime);
            Assert.Throws<OperationCanceledException>(() =>
                CaptureOutput.Save(source, new(path, Overwrite: true), token: lifetime.Token));
            Assert.Equal(2, source.Reads);
            Assert.True(source.LargestBuffer <= 1024 * 1024);
            Assert.Equal("previous", File.ReadAllText(path));
            Assert.Single(folder.GetFiles());
        }
        finally { folder.Delete(true); }
    });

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
    });
}
