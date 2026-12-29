using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class FrozenScrollTargetTests
{
    private static readonly PixelRect Area = new(-240, -120, 160, 80);
    private static readonly ScrollTarget Target = new(11, (uint)Environment.ProcessId + 1, new(-260, -140, 200, 120));

    [Fact]
    public void OnlyTheFirstIntersectingWindowMustStayTheSame()
    {
        var outside = new ScrollTarget(12, (uint)Environment.ProcessId, new(Area.Right, Area.Y, 60, 60));
        var behind = Target with { Window = 13 };
        Assert.Equal(Target, ScrollTarget.FromFreeze(Area, [outside, Target, behind], [Target]));
        Assert.Equal(Target, ScrollTarget.FromFreeze(Area, [Target], [outside, Target, behind]));
        Assert.Null(ScrollTarget.FromFreeze(Area, [Target, behind], [behind, Target]));
    }

    [Fact]
    public void MissingMovedOrReplacedWindowCannotOwnTheFirstFrame()
    {
        Assert.Null(ScrollTarget.FromFreeze(Area, [], [Target]));
        Assert.Null(ScrollTarget.FromFreeze(Area, [Target], []));
        Assert.Null(ScrollTarget.FromFreeze(Area, [Target], [Target with { Window = 12 }]));
        Assert.Null(ScrollTarget.FromFreeze(Area, [Target], [Target with { Process = Target.Process + 1 }]));
        var moved = Target with { Bounds = Target.Bounds with { X = Target.Bounds.X + 1 } };
        Assert.Null(ScrollTarget.FromFreeze(Area, [Target], [moved]));
    }

    [Fact]
    public void SelectionMayFilterPinoraButScrollOwnershipStillSeesTheObstruction()
    {
        var settings = Target with { Window = 12, Process = (uint)Environment.ProcessId };
        var other = settings with { Window = 13 };
        ScrollTarget[] stack = [other, settings, Target];
        Assert.Equal([Target], ScrollTarget.ForSelection(stack));
        Assert.Equal([settings, Target], ScrollTarget.ForSelection(stack, settings.Window));
        Assert.Null(ScrollTarget.FromFreeze(Area, stack, stack));
    }

    [Fact]
    public void NeverSkipAnIneligibleWindowToReachOneBehindIt()
    {
        var front = Target with { Window = 12 };
        ScrollTarget[] blockers =
        [
            front with { Bounds = new(Area.X - 9, Area.Y, 10, 1) },
            front with { Process = (uint)Environment.ProcessId },
            front with { Process = 0 },
            front with { SupportsScroll = false },
            front with { Window = 0 }
        ];
        foreach (var blocker in blockers)
        {
            ScrollTarget[] covered = [blocker, Target];
            Assert.Null(ScrollTarget.FromFreeze(Area, covered, [Target]));
            Assert.Null(ScrollTarget.FromFreeze(Area, [Target], covered));
            Assert.Null(ScrollTarget.FromFreeze(Area, covered, covered));
        }
        var layered = Target with { SupportsScroll = false };
        Assert.Null(ScrollTarget.FromFreeze(Area, [Target], [layered]));
        Assert.Null(ScrollTarget.FromFreeze(Area, [layered], [Target]));
        Assert.Equal([layered], ScrollTarget.ForSelection([layered]));
    }
}
