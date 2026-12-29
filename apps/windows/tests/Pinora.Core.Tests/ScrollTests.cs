using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class ScrollTests
{
    private static CapturedFrame View(int first, int height = 64, int period = 65536, byte reserved = 0)
    {
        byte[] data = new byte[height * 8 * 4];
        for (int i = 0; i < height * 8; i++)
        {
            int value = (first + i / 8) % period;
            data[i * 4] = (byte)value;
            data[i * 4 + 1] = (byte)(value >> 8);
            data[i * 4 + 2] = (byte)(i % 8);
            data[i * 4 + 3] = reserved;
        }
        return new CapturedFrame(new(-100, -50, 8, height), data);
    }

    [Fact]
    public void AutomaticWheelWaitsForNewContentAndStopsOnStalls()
    {
        var pacer = new ScrollPacer();
        Assert.Equal(ScrollDecision.Advance, pacer.Observe(ScrollStep.Unchanged));
        Assert.Equal(ScrollDecision.Wait, pacer.Observe(ScrollStep.Unchanged));
        Assert.Equal(ScrollDecision.Advance, pacer.Observe(ScrollStep.Added));
        Assert.Equal(ScrollDecision.Wait, pacer.Observe(ScrollStep.Unchanged));
        Assert.Equal(ScrollDecision.Wait, pacer.Observe(ScrollStep.Unchanged));
        Assert.Equal(ScrollDecision.Pause, pacer.Observe(ScrollStep.Unchanged));
        Assert.Equal(ScrollDecision.Pause, pacer.Observe(ScrollStep.Unmatched));
        Assert.Equal(ScrollDecision.Pause, pacer.Observe(ScrollStep.Limit));
    }

    [Fact]
    public void IdleChecksAllBlocksAndDoesNotConsumeAnUndoSlot()
    {
        var frame = View(0, 4100);
        var join = new ScrollStitcher(frame, default);
        Assert.Equal(ScrollStep.Unchanged, join.Append(View(0, 4100, reserved: 77), default));
        var changed = frame.Pixels.ToArray();
        changed[^2] ^= 1;
        Assert.Equal(ScrollStep.Unmatched, join.Append(new(frame.Bounds, changed), default));
        Assert.Equal(0, join.UndoCount);
        Assert.Equal(ScrollStep.Added, join.Append(View(4,4100), default));
        Assert.True(join.Undo());
        Assert.Equal(ScrollStep.Added, join.Append(View(10,4100), default));
        Assert.Equal(View(0,4110).Pixels.ToArray(), join.Compose(default).Pixels.ToArray());
    }

    [Fact]
    public void PreviewSamplesAcrossStripsWithoutChangingOutput()
    {
        var stitcher = new ScrollStitcher(View(0, 240), default);
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(100, 240), default));
        var small = stitcher.Thumbnail(default);
        Assert.Equal(256, small.Bounds.Height);
        for (int y = 0; y < 256; y++)
            Assert.Equal((byte)(y * 340 / 256), small.Pixels.Span[y * small.Stride]);
        Assert.Equal(View(0, 340).Pixels.ToArray(), stitcher.Compose(default).Pixels.ToArray());
        Assert.Throws<OperationCanceledException>(() => stitcher.Thumbnail(new(true)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void JoinsBothDirectionsButNeverSwitchesMidCapture(int sign)
    {
        var stitcher = new ScrollStitcher(View(100), default);
        Assert.Equal(ScrollStep.Unchanged, stitcher.Append(View(100, reserved: 255), default));
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(100 + sign), default));
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(100 + sign * 49), default));
        Assert.Equal(ScrollStep.Unmatched, stitcher.Append(View(100 + sign * 40), default));
        Assert.Equal(ScrollStep.Unmatched, stitcher.Append(View(9000), default));
        Assert.Equal(3, stitcher.Count);
        Assert.Equal(113, stitcher.Height);
        Assert.Equal(View(sign == 1 ? 100 : 51, 113).Pixels.ToArray(), stitcher.Compose(default).Pixels.ToArray());
    }

    [Fact]
    public void RepetitionNoiseAndInsufficientOverlapNeverReplaceAcceptedRows()
    {
        foreach (int period in new[] { 2, 7, 19 })
        {
            var repeated = new ScrollStitcher(View(0, period: period), default);
            Assert.Equal(ScrollStep.Unmatched, repeated.Append(View(1, period: period), default));
        }
        var original = View(0);
        var stitcher = new ScrollStitcher(original, default);
        Assert.Equal(ScrollStep.Unmatched, stitcher.Append(View(49), default));
        var frame = View(32);
        var pixels = frame.Pixels.ToArray();
        pixels[100] ^= 1;
        Assert.Equal(ScrollStep.Unmatched, stitcher.Append(new(frame.Bounds, pixels), default));
        Assert.Equal(original.Pixels.ToArray(), stitcher.Compose(default).Pixels.ToArray());
        Assert.Equal(ScrollStep.Added, stitcher.Append(frame, default));
    }

    [Fact]
    public void StartingRequiresSpaceForAnotherCompleteRow()
    {
        Assert.False(ScrollStitcher.CanStart(new(0, 0, 1, 31)));
        Assert.True(ScrollStitcher.CanStart(new(0, 0, 16384, 32)));
        Assert.False(ScrollStitcher.CanStart(new(0, 0, 16385, 32)));
        Assert.True(ScrollStitcher.CanStart(new(0, 0, 1, 16383)));
        Assert.False(ScrollStitcher.CanStart(new(0, 0, 1, 16384)));
        Assert.True(ScrollStitcher.CanStart(new(0, 0, 4000, 3999)));
        Assert.False(ScrollStitcher.CanStart(new(0, 0, 4000, 4000)));
        Assert.True(ScrollStitcher.Fits(new(0, 0, 4096, 3906)));
        Assert.False(ScrollStitcher.CanStart(new(0, 0, 4096, 3906)));
    }

    [Fact]
    public void LastRowsIncludeFixedBarsAndUndoReopensCapacity()
    {
        const int height = 16380;
        var join = new ScrollStitcher(View(10, height), default, 8, 4);
        Assert.Equal(ScrollStep.Limit, join.Append(View(15, height), default));
        Assert.True(join.CanAppend);
        var last = View(14, height);
        Assert.Equal(ScrollStep.Added, join.Append(last, default, 1));
        Assert.Equal(16384, join.Height);
        Assert.False(join.CanAppend);
        Assert.Equal(ScrollStep.Limit, join.Append(last, default));
        Assert.True(join.Undo());
        Assert.True(join.CanAppend);
        Assert.Equal(ScrollStep.Added, join.Append(View(6, height), default, -1));
        Assert.False(join.CanAppend);
    }

    [Fact]
    public void BudgetsCancellationAndGeometryAreCheckedBeforeMutation()
    {
        Assert.False(ScrollStitcher.Fits(new(0, 0, 1, 31)));
        Assert.False(ScrollStitcher.Fits(new(0, 0, 4000, 4001)));
        var stitcher = new ScrollStitcher(View(0), default);
        Assert.Throws<ArgumentException>(() => stitcher.Append(View(1, 63), default));
        Assert.Throws<OperationCanceledException>(() => stitcher.Append(View(1), new(true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => stitcher.Append(View(1), default, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => stitcher.Append(View(1), default, -2));
        for (int i = 1; i < 128; i++)
            Assert.Equal(ScrollStep.Added, stitcher.Append(View(i), default));
        Assert.False(stitcher.CanAppend);
        Assert.Equal(ScrollStep.Limit, stitcher.Append(View(127), default));
        Assert.Equal(ScrollStep.Limit, stitcher.Append(View(128), default));
        Assert.Equal(128, stitcher.Count);
        Assert.Equal(191, stitcher.Height);
        Assert.True(stitcher.Undo());
        Assert.True(stitcher.CanAppend);
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(127), default));
        var tall = new ScrollStitcher(View(0, 16384), default);
        Assert.False(tall.CanAppend);
        Assert.Equal(ScrollStep.Limit, tall.Append(View(1, 16384), default));
        Assert.Equal(16384, tall.Height);
    }
}
