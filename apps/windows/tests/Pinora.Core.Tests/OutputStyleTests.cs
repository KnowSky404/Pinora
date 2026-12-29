using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class OutputStyleTests
{
    [Fact]
    public void MeasureChecksBothSourceAndPaddedAreaBeforeReadingPixels()
    {
        var plain = default(OutputStyle);
        Assert.Equal((8000, 6000), plain.Measure(8000, 6000));
        Assert.Throws<ArgumentOutOfRangeException>(() => plain.Measure(int.MaxValue, 2));

        var style = plain with { Radius = 16384, Border = 1, Shadow = 2 };
        Assert.Equal((8000, 6000), style.Measure(7994, 5994));
        Assert.Throws<ArgumentOutOfRangeException>(() => style.Measure(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => style.Measure(7995, 5994));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            style.ApplyRows(7995, 5994, default, (_, _, _) => Assert.Fail("Read oversized image.")));
        Assert.Throws<InvalidDataException>(() => (style with { Shadow = 1025 }).Measure(1, 1));
    }

    [Fact]
    public void TransparentSourceCompositesOverMatteWithSeparateBorderAndShadow()
    {
        var style = new OutputStyle(0, 1, 2, new(255, 0, 0), new(255, 255, 255), new(0,0,0), 100);
        var result = style.Apply([0,0,0,0], 1, 1, default);
        Assert.Equal(7, result.Width);
        Assert.Equal(7, result.Height);
        Assert.Equal(new byte[] {255,255,255,255}, result.Pixels.AsSpan(24 * 4, 4).ToArray());
        Assert.Equal(new byte[] {0,0,255,255}, result.Pixels.AsSpan(23 * 4, 4).ToArray());
        Assert.True(result.Pixels[21 * 4] > result.Pixels[22 * 4]);
        Assert.Throws<OperationCanceledException>(() => style.Apply(new byte[4], 1, 1, new(true)));
    }

    [Fact]
    public void WebpConstantTreeMatchesIndependentlyDecodedFixture()
    {
        using var stream = new MemoryStream();
        WebpLossless.Write(stream, 1, 1, new byte[] {128,129,130,131}, default);
        Assert.Equal(Convert.FromBase64String("UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEGhgBQvYwQIAAA=="), stream.ToArray());
        Assert.Throws<OperationCanceledException>(() => WebpLossless.Write(stream, 1, 1, new byte[4], new(true)));
    }

    [Fact]
    public void WebpReusesTheFirstStripWhenAllChannelsAlreadyVary()
    {
        const int width = 1024, height = 257;
        var pixels = new byte[width * height * 4];
        pixels.AsSpan(4, 4).Fill(255);
        using var expected = new MemoryStream();
        using var actual = new MemoryStream();
        WebpLossless.Write(expected, width, height, pixels, default);
        int next = 0;
        WebpLossless.WriteRows(actual, width, height, default, (y, count, buffer) =>
        {
            Assert.Equal(next, y);
            pixels.AsSpan(y * width * 4, count * width * 4).CopyTo(buffer);
            next += count;
        });
        Assert.Equal(height, next);
        Assert.True(expected.ToArray().AsSpan().SequenceEqual(actual.ToArray()));
    }

    [Fact]
    public void WebpSideLimitIsIndependentOfMeasurement()
    {
        using var stream = new MemoryStream();
        var pixels = new byte[16384 * 4];
        WebpLossless.Write(stream, 16384, 1, pixels, default);
        WebpLossless.Write(stream, 1, 16384, pixels, default);

        var longer = new byte[16385 * 4];
        Assert.Equal((16385, 1), default(OutputStyle).Measure(16385, 1));
        Assert.Throws<InvalidDataException>(() => WebpLossless.Write(stream, 16385, 1, longer, default));
        Assert.Throws<InvalidDataException>(() => WebpLossless.Write(stream, 1, 16385, longer, default));
    }

    [Fact]
    public void StripsReuseOneBufferAndMatchFullSourceAcrossPartialLastStrip()
    {
        const int width = 1024, height = 513;
        var input = new byte[width * height * 4];
        new Random(123).NextBytes(input);
        var style = new OutputStyle(15, 3, 8, new(1,2,3), null, new(50,60,70), 70);
        var expected = style.Apply(input, width, height, default);
        byte[]? first = null;
        int reads = 0;
        var actual = style.ApplyRows(width, height, default, (y, count, buffer) =>
        {
            Assert.Same(first ??= buffer, buffer);
            Assert.Equal(1024 * 1024, buffer.Length);
            Assert.Equal(256 * reads++, y);
            input.AsSpan(y * width * 4, count * width * 4).CopyTo(buffer);
        });
        var size = style.Measure(width, height);
        Assert.Equal((1046, 535), size);
        Assert.Equal(size, (expected.Width, expected.Height));
        Assert.Equal(size, (actual.Width, actual.Height));
        Assert.Equal(3, reads);
        Assert.True(expected.Pixels.AsSpan().SequenceEqual(actual.Pixels));
    }

    [Fact]
    public void CancelBetweenStripsDoesNotReadMorePixels()
    {
        using var cancel = new CancellationTokenSource();
        int reads = 0;
        Assert.Throws<OperationCanceledException>(() => default(OutputStyle).ApplyRows(1024, 512,
            cancel.Token, (_, _, _) => { reads++; cancel.Cancel(); }));
        Assert.Equal(1, reads);
    }
}
