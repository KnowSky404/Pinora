using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class OutputStyleTests
{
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
        Assert.Throws<InvalidDataException>(() => WebpLossless.Write(stream, 16385, 1, [], default));
        Assert.Throws<OperationCanceledException>(() => WebpLossless.Write(stream, 1, 1, new byte[4], new(true)));
    }
}
