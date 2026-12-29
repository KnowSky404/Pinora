using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class PinTransformTileTests
{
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
