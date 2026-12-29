using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinTransformTileTests(ITestOutputHelper log)
{
    [Fact]
    public Task Rotating4KDoesNotAllocateAnIntermediateFullFrame() => StaThread.Run(() =>
    {
        const int width = 3840, height = 2160;
        var pixels = new byte[width * height * 4];
        new Random(71).NextBytes(pixels);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        source.Freeze();
        var appearance = new PinAppearance(1, true, false, false);
        var warmup = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        _ = PinWindow.Transform(warmup, appearance, default);

        long start = GC.GetAllocatedBytesForCurrentThread();
        var result = PinWindow.Transform(source, appearance, default);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        log.WriteLine($"4K rotation and mirroring allocated {bytes} managed bytes on this thread.");
        Assert.True(bytes < 3 * 1024 * 1024);
        Assert.True(result.IsFrozen);
        Assert.Equal((height, width), (result.PixelWidth, result.PixelHeight));
        var row = new byte[height * 4];
        result.CopyPixels(new System.Windows.Int32Rect(0, 0, height, 1), row, height * 4, 0);
        for (int x = 0; x < height; x++)
            Assert.True(row.AsSpan(x * 4, 4).SequenceEqual(pixels.AsSpan(((height - x) * width - 1) * 4, 4)));
    });

    [Theory]
    [InlineData(513, 519, 0, true, false, false)]
    [InlineData(517, 513, 1, true, true, true)]
    [InlineData(1025, 511, 2, false, false, true)]
    [InlineData(511, 1025, 3, false, true, false)]
    public Task TransformedEdgesMatchTheWholeImageAcrossThreads(
        int width, int height, int turns, bool mirror, bool gray, bool invert) => StaThread.Run(() =>
    {
        var pixels = new byte[width * height * 4];
        new Random(42).NextBytes(pixels);
        pixels[3] = 255;
        pixels[^1] = 0;
        var source = BitmapSource.Create(width, height, 144, 144, PixelFormats.Bgra32, null, pixels, width * 4);
        source.Freeze();
        var appearance = new PinAppearance(turns, mirror, gray, invert);
        var expected = appearance.TransformBgra(pixels, width, height, default);

        Assert.Throws<OperationCanceledException>(() => PinWindow.Transform(source, appearance, new(true)));
        var work = Task.Run(() => PinWindow.Transform(source, appearance, default));
        StaThread.Until(() => work.IsCompleted);
        var result = work.GetAwaiter().GetResult();

        Assert.True(result.IsFrozen);
        Assert.Equal(PixelFormats.Bgra32, result.Format);
        Assert.Equal((96d, 96d), (result.DpiX, result.DpiY));
        Assert.Equal(turns % 2 == 0 ? (width, height) : (height, width), (result.PixelWidth, result.PixelHeight));
        var actual = new byte[pixels.Length];
        result.CopyPixels(actual, result.PixelWidth * 4, 0);
        Assert.True(expected.AsSpan().SequenceEqual(actual), "Transformed BGRA pixels differ from the whole-image result.");
        source.CopyPixels(actual, width * 4, 0);
        Assert.True(pixels.AsSpan().SequenceEqual(actual), "The original image changed.");
    });
}
