using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class SelectionToolTests
{
    [Fact]
    public void GripsMatchPhysicalDragHandlesAcrossDisplayOrigins()
    {
        PixelRect desktop = new(-120, -80, 240, 160);
        PixelRect box = new(-40, -30, 80, 60);
        var grips = SelectionTools.Grips(box).ToArray();
        Assert.Equal(8, grips.Length);
        var handles = grips.Select(p => new RegionDrag(box, p, desktop, 9).Handle).ToArray();
        Assert.Equal(8, handles.Distinct().Count());
        Assert.DoesNotContain(RegionHandle.New, handles);
        Assert.DoesNotContain(RegionHandle.Move, handles);
        Assert.Empty(SelectionTools.Grips(new(0, 0, 1, 1)));
    }

    [Fact]
    public void KeyboardAdjustmentClampsMovementAndResizesOnlyTheChosenEdge()
    {
        PixelRect desktop = new(-100, -20, 200, 80);
        PixelRect box = new(-96, -16, 20, 12);
        PixelRect Adjust(int dx, int dy, bool resize, bool shift) =>
            SelectionTools.Adjust(box, desktop, dx, dy, resize, shift);
        Assert.Equal(box with { X = -100 }, Adjust(-1, 0, false, true));
        Assert.Equal(box with { Y = -6 }, Adjust(0, 1, false, true));
        Assert.Equal(box with { X = -95 }, Adjust(1, 0, false, false));
        Assert.Equal(new PixelRect(-97, -16, 21, 12), Adjust(-1, 0, true, false));
        Assert.Equal(new PixelRect(-96, -15, 20, 11), Adjust(0, -1, true, true));
        Assert.Equal(box with { Width = 19 }, Adjust(1, 0, true, true));
        Assert.Equal(box with { Height = 13 }, Adjust(0, 1, true, false));
        box = new(-100, -20, 1, 1);
        Assert.Equal(box, Adjust(-1, 0, true, false));
        Assert.Equal(box, Adjust(0, -1, true, true));
    }

    [Fact]
    public void OversizeStepsMustShrinkAndStillIntersectADisplay()
    {
        PixelRect[] screens = [new(0, 0, 300, 200), new(9000, 7000, 300, 200)];
        var desktop = PixelRect.Enclose(screens);
        var box = new PixelRect(50, 50, 8000, 6001);
        Assert.False(SelectionTools.Fits(box, desktop, screens));
        Assert.False(SelectionTools.Fits(box, desktop, screens, box.Area));
        Assert.False(SelectionTools.Fits(box, desktop, screens, box.Area - 1));
        Assert.True(SelectionTools.Fits(box, desktop, screens, box.Area + 1));
        Assert.False(SelectionTools.Fits(box with { X = 300 }, desktop, screens, box.Area + 1));
        Assert.False(SelectionTools.Fits(box with { X = -1 }, desktop, screens, box.Area + 1));
    }

    [Fact]
    public void BoundsAndAspectRetainPhysicalOriginAndRejectOverflowAndGaps()
    {
        PixelRect[] screens = [new(-200, -50, 200, 150), new(0, 0, 300, 150)];
        var desktop = PixelRect.Enclose(screens);
        var region = new PixelRect(-80, -40, 163, 120);
        Assert.True(SelectionTools.Fits(region, desktop, screens));
        Assert.True(SelectionTools.Fits(new(299, 149, 1, 1), desktop, screens));
        Assert.False(SelectionTools.Fits(new(299, 149, 2, 1), desktop, screens));
        Assert.False(SelectionTools.Fits(new(10, -50, 10, 10), desktop, screens));
        Assert.False(SelectionTools.Fits(new(int.MaxValue, 0, 2, 1), desktop, screens));
        Assert.False(SelectionTools.Fits(new(0, 0, 0, 2), desktop, screens));
        Assert.Equal(new PixelRect(-80, -40, 160, 90), SelectionTools.FitAspect(region, 16, 9));
        Assert.Null(SelectionTools.FitAspect(new(0, 0, 1, 1), 16, 9));
    }

    [Fact]
    public void CoordinatesOnlyHistoryIsBoundedDistinctAndInvalidatedByLayout()
    {
        var recent = new RegionHistory();
        PixelRect a = new(-150, 0, 150, 150), b = new(0, 0, 150, 150);
        Assert.Empty(recent.ForLayout([a, b]));
        for (int i = 0; i < 14; i++)
            recent.Remember(new(i, 0, 1, 1));
        recent.Remember(new(7, 0, 1, 1));
        var snapshot = recent.ForLayout([b, a]);
        Assert.Equal(12, snapshot.Distinct().Count());
        Assert.Equal(7, snapshot[0].X);
        Assert.Empty(recent.ForLayout([b]));
    }

    [Fact]
    public void FrozenPixelUsesBgrAndIgnoresPaddingByte()
    {
        var f = new CapturedFrame(new(-1, -2, 1, 2), [0, 0, 0, 255, 15, 90, 255, 0]);
        Assert.Null(PixelColor.Read(f, new(0, -1)));
        Assert.Equal("#FF5A0F", PixelColor.Read(f, new(-1, -1))?.Format(SampleFormat.Hex));
        Assert.Equal("hsi(0°, 0%, 0%)", PixelColor.Read(f, new(-1, -2))?.Format(SampleFormat.Hsi));
        Assert.Equal("hsl(300deg, 100%, 50%)", new PixelColor(255, 0, 255).Format(SampleFormat.Hsl));
        Assert.Equal("hsv(120°, 100%, 100%)", new PixelColor(0, 255, 0).Format(SampleFormat.Hsv));
        Assert.Equal("hsi(240°, 100%, 33.3%)", new PixelColor(0, 0, 255).Format(SampleFormat.Hsi));
    }
}
