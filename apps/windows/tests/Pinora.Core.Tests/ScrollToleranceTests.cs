using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class ScrollToleranceTests
{
    private static CapturedFrame Rows(int first, int body = 64, int noise = 0, int period = 255)
    {
        byte[] pixels = new byte[64 * (body + 12) * 4];
        for (int y = 0; y < body + 12; y++)
        for (int x = 0; x < 64; x++)
        {
            int index = (y * 64 + x) * 4;
            pixels[index] = (byte)(y < 8 ? 255 : y >= body + 8 ? 254 : (first + y - 8) % period);
            pixels[index + 1] = (byte)(x < noise && y >= 8 && y < body + 8 ? 128 : x);
        }
        return new CapturedFrame(new(0,0,64,body + 12), pixels);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(1, 1)]
    [InlineData(-1, 1)]
    public void OppositeFirstMoveLeavesTheAnchorIntact(int sign, int noise)
    {
        var first = Rows(100);
        var capture = new ScrollStitcher(first, default, 8, 4, noise != 0);
        var moved = Rows(100 + sign * 12, noise: noise);
        Assert.Equal(ScrollStep.Unmatched, capture.Append(moved, default, -sign));
        Assert.Equal((1, 76, 0, 0), (capture.Count, capture.Height, capture.Direction, capture.UndoCount));
        Assert.Null(capture.LastJoinRow);
        Assert.True(first.Pixels.Span.SequenceEqual(capture.Compose(default).Pixels.Span));
        Assert.Equal(ScrollStep.Added, capture.Append(moved, default, sign));
        Assert.Equal(ScrollStep.Unmatched, capture.Append(first, default, -sign));
        Assert.Equal(sign, capture.Direction);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void UndoRestoresExactAnchorAndSingleFixedBars(int sign)
    {
        var capture = new ScrollStitcher(Rows(100), default, 8, 4, true);
        Assert.False(capture.Undo());
        Assert.Equal(ScrollStep.Added, capture.Append(Rows(100 + sign * 12, noise: 1), default));
        Assert.Equal(capture.Compose(default).Pixels.ToArray(), capture.Thumbnail(default).Pixels.ToArray());
        Assert.True(capture.Undo());
        Assert.Equal(0, capture.Direction);
        Assert.Equal(Rows(100).Pixels.ToArray(), capture.Compose(default).Pixels.ToArray());
        Assert.Equal(ScrollStep.Added, capture.Append(Rows(100 - sign * 10), default));
        Assert.Equal(ScrollStep.Added, capture.Append(Rows(100 - sign * 20), default));
        Assert.True(capture.Undo());
        Assert.Equal(-sign, capture.Direction);
        Assert.Equal(ScrollStep.Unchanged, capture.Append(Rows(100 - sign * 10), default));
        Assert.True(capture.Undo());
        Assert.Equal(0, capture.Direction);
        Assert.False(capture.Undo());
        Assert.Equal(Rows(100).Pixels.ToArray(), capture.Compose(default).Pixels.ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void FixedBarsAppearOnceAndSparseMotionRequiresOptIn(int sign)
    {
        var strict = new ScrollStitcher(Rows(100), default, 8, 4);
        Assert.Equal(ScrollStep.Unmatched, strict.Append(Rows(100 + sign * 16, noise: 1), default));
        Assert.Equal(ScrollStep.Added, strict.Append(Rows(100 + sign * 16), default));
        Assert.Equal(Rows(sign > 0 ? 100 : 84, 80).Pixels.ToArray(), strict.Compose(default).Pixels.ToArray());
        var elastic = new ScrollStitcher(Rows(100), default, 8, 4, true);
        Assert.Equal(ScrollStep.Unmatched, elastic.Append(Rows(100 + sign * 16, noise: 2), default));
        Assert.Equal(ScrollStep.Added, elastic.Append(Rows(100 + sign * 16, noise: 1), default));
        Assert.Equal(92, elastic.Height);
        Assert.Equal(sign > 0 ? 72 : 24, elastic.LastJoinRow);
        Assert.Equal(8, elastic.FixedTop);
        Assert.Equal(4, elastic.FixedBottom);
        Assert.True(elastic.Tolerant);
        Assert.True(strict.Undo());
        Assert.Null(strict.LastJoinRow);
        Assert.Equal(ScrollStep.Unmatched, elastic.Append(Rows(100), default));
        Assert.Equal(2, elastic.Count);
        Assert.Equal(255, elastic.Compose(default).Pixels.Span[0]);
        Assert.Equal(254, elastic.Compose(default).Pixels.Span[^4]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void UndoRetainsEightAnchorsAndResumesAtTheRestoredFrame(int sign)
    {
        var capture = new ScrollStitcher(Rows(100), default, 8, 4);
        for (int i = 1; i <= 10; i++)
            Assert.Equal(ScrollStep.Added, capture.Append(Rows(100 + sign * i * 8), default));
        Assert.Equal(8, capture.UndoCount);
        for (int i = 9; i >= 2; i--)
        {
            Assert.True(capture.Undo());
            Assert.Equal(76 + i * 8, capture.Height);
            Assert.Equal(ScrollStep.Unchanged, capture.Append(Rows(100 + sign * i * 8), default));
        }
        Assert.False(capture.CanUndo);
        Assert.Equal(ScrollStep.Added, capture.Append(Rows(100 + sign * 24), default));
        Assert.Equal(Rows(sign > 0 ? 100 : 76, 88).Pixels.ToArray(), capture.Compose(default).Pixels.ToArray());
    }

    [Fact]
    public void RejectAmbiguousMotionAndInvalidFixedRows()
    {
        var elastic = new ScrollStitcher(Rows(0, period: 5), default, 8, 4, true);
        Assert.Equal(ScrollStep.Unmatched, elastic.Append(Rows(3, noise: 1, period: 5), default));
        Assert.Equal(1, elastic.Count);
        Assert.Throws<ArgumentException>(() => new ScrollStitcher(Rows(0), default, 45, 0));
        Assert.Throws<ArgumentException>(() => new ScrollStitcher(Rows(0), default, -1, 1));
    }
}
