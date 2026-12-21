using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class AnnotationHistoryStateTests
{
    [Fact]
    public void PendingPolylineTemporarilyBlocksRedoWithoutDiscardingIt()
    {
        var undone = new AnnotationHistoryState(false, true, false);
        Assert.False(undone.CanUndo);
        Assert.True(undone.CanRedo);

        var drawing = undone with { HasPolylineDraft = true };
        Assert.True(drawing.CanUndo);
        Assert.False(drawing.CanRedo);

        var cancelled = drawing with { HasPolylineDraft = false };
        Assert.True(cancelled.CanRedo);
        Assert.False(cancelled.CanUndo);
    }
}
