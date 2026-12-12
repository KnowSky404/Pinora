using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class EffectTests
{
    [Fact]
    public void MosaicRoundsPartialTilesIndependently()
    {
        byte[] pixels = [0, 10, 0, 255, 9, 11, 0, 255, 240, 1, 0, 255];
        RegionEffect.Apply(pixels, 3, 1, EffectKind.Mosaic, 2, default);
        Assert.Equal(new byte[] { 5, 11, 0, 255, 5, 11, 0, 255, 240, 1, 0, 255 }, pixels);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(128)]
    public void SlidingBlurMatchesClippedReference(int radius)
    {
        const int w = 17, h = 9;
        var input = new byte[w * h * 4];
        new Random(42).NextBytes(input);
        for (int i = 3; i < input.Length; i += 4)
            input[i] = 255;
        var actual = input.ToArray();
        RegionEffect.Apply(actual, w, h, EffectKind.Blur, radius, default);
        for (int pass = 0; pass < 2; pass++)
        {
            var target = new byte[input.Length];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            for (int c = 0; c < 4; c++)
            {
                double sum = 0;
                int count = 0;
                for (int delta = -radius; delta <= radius; delta++)
                {
                    int tx = pass == 0 ? x + delta : x;
                    int ty = pass == 0 ? y : y + delta;
                    if (tx < 0 || tx >= w || ty < 0 || ty >= h)
                        continue;
                    sum += input[(ty * w + tx) * 4 + c];
                    count++;
                }
                target[(y * w + x) * 4 + c] = (byte)Math.Round(sum / count);
            }
            input = target;
        }
        Assert.Equal(input, actual);
    }

    [Fact]
    public void OversizedAndCancelledEffectsDoNotModifyPixels()
    {
        var data = new byte[4];
        Assert.Throws<ArgumentException>(() => RegionEffect.Apply(data, 4096, 4097, EffectKind.Blur, 10, default));
        Assert.Throws<OperationCanceledException>(() => RegionEffect.Apply(data, 1, 1, EffectKind.Mosaic, 4, new(true)));
        Assert.All(data, value => Assert.Equal(0, value));
    }
}
