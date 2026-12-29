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
public sealed class PinTransformProbe(ITestOutputHelper log)
{
    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(1920, 1080)]
    public Task CompareRotatedPixelsAndManagedMemory(int width, int height) => StaThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("PINORA_TRANSFORM_PROBE") != "1") return;
        int[] sides = [0, 512, 256, 240, 128];
        var pixels = new byte[width * height * 4];
        new Random(71).NextBytes(pixels);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        source.Freeze();
        var appearance = new PinAppearance(1, true, false, false);
        var previous = new PreviousAppearance(1, true, false, false);
        var expected = previous.TransformBgra(pixels, width, height, default);
        var actual = new byte[expected.Length];
        var elapsed = sides.Select(_ => new double[40]).ToArray();
        var read = sides.Select(_ => new double[40]).ToArray();
        var memory = sides.Select(_ => new long[40]).ToArray();
        for (int i = -5; i < 40; i++)
        for (int pass = 0; pass < sides.Length; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            int index = (i + sides.Length + pass) % sides.Length;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var result = index == 0 ? Previous(source, previous, default) : PinWindow.Transform(source, appearance, default, sides[index]);
            double time = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            result.CopyPixels(actual, height * 4, 0);
            double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.True(expected.AsSpan().SequenceEqual(actual));
            if (i < 0) continue;
            elapsed[index][i] = time;
            memory[index][i] = bytes;
            read[index][i] = total;
        }
        for (int index = 0; index < sides.Length; index++)
        {
            Array.Sort(memory[index]);
            string name = index == 0 ? "36e9fa8" : $"side{sides[index]}";
            log.WriteLine($"{width} WPF {name} median allocated={(memory[index][19] + memory[index][20]) / 2} bytes");
            foreach (var (kind, times) in new[] { ("transform", elapsed[index]), ("with read", read[index]) })
            {
                Array.Sort(times);
                log.WriteLine($"{width} WPF {name} {kind} n=40 median={(times[19]+times[20])/2:F3} ms p95={times[37]:F3} ms");
            }
        }
    });

    private static BitmapSource Previous(BitmapSource source, PreviousAppearance appearance, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new byte[CapturedFrame.ByteCount(new(0, 0, width, height))];
        int stride = width * 4;
        int rows = Math.Min(height, Math.Max(1, 1024 * 1024 / stride));
        var band = new byte[rows * stride];
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        for (int y = 0; y < height; y += rows)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(rows, height - y);
            bgra.CopyPixels(new Int32Rect(0, y, width, count), band, stride, 0);
            appearance.TransformRows(band.AsSpan(0, count * stride), width, height, y, pixels, token);
        }
        token.ThrowIfCancellationRequested();
        var (w, h) = appearance.Size(width, height);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        result.Freeze();
        return result;
    }
}
