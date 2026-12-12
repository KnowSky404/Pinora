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
