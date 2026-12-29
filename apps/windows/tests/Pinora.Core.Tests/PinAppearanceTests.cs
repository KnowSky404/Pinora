using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class PinAppearanceTests
{
    [Fact]
    public void FlipsFollowDisplayedAxesAndFourTurnsRestoreSource()
    {
        byte[] pixels = [1, 0, 0, 7, 2, 0, 0, 8, 3, 0, 0, 9, 4, 0, 0, 10, 5, 0, 0, 11, 6, 0, 0, 12];
        var right = new PinAppearance().Apply(PinChange.Clockwise);
        Assert.Equal((3, 2), right.Size(2, 3));
        byte[] Blue(PinAppearance state) => state.TransformBgra(pixels, 2, 3, default)
            .Where((_, index) => index % 4 == 0).ToArray();
        Assert.Equal(new byte[] { 5, 3, 1, 6, 4, 2 }, Blue(right));
        Assert.Equal(new byte[] { 1, 3, 5, 2, 4, 6 }, Blue(right.Apply(PinChange.Horizontal)));
        Assert.Equal(new byte[] { 6, 4, 2, 5, 3, 1 }, Blue(right.Apply(PinChange.Vertical)));
        Assert.Equal(default, right.Apply(PinChange.Counterclockwise));
        Assert.Equal(default, right.Apply(PinChange.Clockwise).Apply(PinChange.Clockwise).Apply(PinChange.Clockwise));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RowBandsMatchInverseMappingForEveryRotationAndMirror(bool invert)
    {
        byte[] input = Enumerable.Range(0, 60).Select(i => (byte)i).ToArray();
        for (int turns = 0; turns < 4; turns++)
        foreach (bool mirror in new[] { false, true })
        {
            var view = new PinAppearance(turns, mirror, false, invert);
            var output = new byte[60];
            view.TransformRows(input.AsSpan(0, 40), 5, 3, 0, output, default);
            view.TransformRows(input.AsSpan(40), 5, 3, 2, output, default);
            var (w, h) = view.Size(5, 3);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (sx, sy) = turns switch { 0 => (x,y), 1 => (y,2-x), 2 => (4-x,2-y), _ => (4-y,x) };
                int i = (sy * 5 + (mirror ? 4 - sx : sx)) * 4;
                int j = (y * w + x) * 4;
                for (int c = 0; c < 3; c++)
                    Assert.Equal(invert ? 255 - input[i + c] : input[i + c], output[j + c]);
                Assert.Equal(input[i + 3], output[j + 3]);
            }
        }
    }

    [Fact]
    public void EveryRegionMatchesItsTransformedPixels()
    {
        const int width = 5, height = 3;
        var input = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++) input[i * 4 + 3] = (byte)i;
        for (int turns = 0; turns < 4; turns++)
        foreach (bool mirror in new[] { false, true })
        {
            var view = new PinAppearance(turns, mirror, true, true);
            var output = view.TransformBgra(input, width, height, default);
            int stride = view.Size(width, height).Width;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            for (int h = 1; h <= height - y; h++)
            for (int w = 1; w <= width - x; w++)
            {
                var source = new PixelRect(x, y, w, h);
                var target = view.TransformBounds(source, width, height);
                Assert.Equal(source.Area, target.Area);
                for (int i = 0; i < width * height; i++)
                {
                    int original = output[i * 4 + 3];
                    Assert.Equal(source.Contains(new(original % width, original / width)),
                        target.Contains(new(i % stride, i / stride)));
                }
            }
        }
    }

    [Fact]
    public void BoundsRejectInvalidImagesRegionsAndTurns()
    {
        var view = new PinAppearance();
        PixelRect pixel = new(0, 0, 1, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => view.TransformBounds(pixel, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => view.TransformBounds(pixel, 8000, 6001));
        PixelRect[] invalid = [default, new(-1, 0, 1, 1), new(0, -1, 1, 1), new(4, 1, 2, 1),
            new(0, 2, 1, 2), new(int.MaxValue, 0, 1, 1), new(1, 1, 1, int.MaxValue)];
        foreach (var region in invalid)
            Assert.Throws<ArgumentOutOfRangeException>(() => view.TransformBounds(region, 5, 3));
        Assert.Throws<InvalidOperationException>(() => (view with { Turns = 4 }).TransformBounds(pixel, 1, 1));
    }

    [Fact]
    public void InvalidRowBandsCannotOverwriteTheInput()
    {
        var view = new PinAppearance();
        byte[] input = new byte[24];
        Assert.Throws<ArgumentException>(() => view.TransformRows(input, 2, 3, 0, input, default));
        Assert.Throws<ArgumentException>(() => view.TransformRows(new byte[7], 2, 3, 0, input, default));
        Assert.Throws<ArgumentException>(() => view.TransformRows(new byte[8], 2, 3, 3, input, default));
        Assert.Throws<OperationCanceledException>(() => view.TransformRows(new byte[8], 2, 3, 2, input, new(true)));
    }

    [Fact]
    public void LegacyWeightsPreserveAlphaAndCancellation()
    {
        var gray = new PinAppearance().Apply(PinChange.Grayscale);
        var both = gray.Apply(PinChange.Invert);
        byte[] original = [0, 0, 255, 72];
        Assert.Equal(new byte[] { 54, 54, 54, 72 }, gray.TransformBgra(original, 1, 1, default));
        Assert.Equal(new byte[] { 201, 201, 201, 72 }, both.TransformBgra(original, 1, 1, default));
        Assert.Equal(new byte[] { 0, 0, 255, 72 }, original);
        Assert.Equal(both, both.Apply(PinChange.Horizontal).Apply(PinChange.ResetOrientation));
        Assert.Throws<OperationCanceledException>(() => both.TransformBgra(original, 1, 1, new(true)));
    }
}
