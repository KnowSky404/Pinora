using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class GifPlanTests
{
    // 4 x 3 red canvas, blue pixel, then restore previous and draw green.
    private static byte[] Example() => Convert.FromBase64String(
        "R0lGODlhBAADAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwECAAAh+QQECgAAACwAAAAABAADAAAICAABCBxIUGBAACH5BA0UAAIALAEAAQABAAEAgf8AAAAA/wAAAAAAAAgEAAMEBAAh+QQFHgACACwBAAEAAgABAIH/AAAAgAAAAAAAAAAIBQABBAgIADs=");

    [Fact]
    public void ChecksOffsetsTimingDisposalAndTrailer()
    {
        var data = Example();
        var plan = GifPlan.Inspect([.. data, 0, 1], 1000, default);
        Assert.Equal(2, plan.Repeat);
        Assert.Equal(data.Length, plan.EncodedLength);
        Assert.Equal(3, plan.Frames.Count);
        Assert.Equal(new PixelRect(1, 1, 1, 1), plan.Frames[1].Region);
        Assert.Equal(3, plan.Frames[1].Disposal);
        Assert.Equal(new[] { 100, 200, 300 }, plan.Frames.Select(frame => frame.Delay));
        Assert.False(plan.FirstOnly);
        var first = GifPlan.Inspect(data, 12, default);
        Assert.True(first.FirstOnly);
        Assert.Single(first.Frames);
        Assert.Equal(0, first.Repeat);
    }

    [Fact]
    public void RejectsTruncatedBlocksInvalidExtentsAndOverBudgetInputs()
    {
        var data = Example();
        for (int length = 0; length < data.Length; length++)
            Assert.Throws<InvalidDataException>(() => GifPlan.Inspect(data[..length], 1000, default));
        Assert.Throws<InvalidDataException>(() => GifPlan.Inspect(data, 11, default));
        Assert.Throws<OperationCanceledException>(() => GifPlan.Inspect(data, 1000, new(true)));
        int position = Array.IndexOf(data, (byte)0x2c);
        data[position + 1] = 99;
        Assert.Throws<InvalidDataException>(() => GifPlan.Inspect(data, 1000, default));
    }
}
