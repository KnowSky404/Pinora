using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class CaptureChromeLayoutTests
{
    [Theory]
    [InlineData(0, 220, 0, 0, 0)]
    [InlineData(40, 80, 128, 46, 0)]
    [InlineData(0, 160, 0, 80, 174)]
    public void SessionNoticeDoesNotCoverTheSizeOrHint(double y, double height,
        double barY, double barHeight, double noticeY)
    {
        var viewport = new DipRect(0, 0, 380, 220);
        var selection = new DipRect(0, y, 380, height);
        var bar = new DipRect(0, barY, 380, barHeight);
        var notice = new DipRect(12, noticeY, 356, 46);
        var size = new DipRect(0, 0, 330, 24);
        Assert.True(CaptureChromeLayout.Label(viewport, selection, size, bar).Intersects(notice));
        var label = CaptureChromeLayout.Label(viewport, selection, size, bar, notice);
        AssertInside(viewport, label);
        Assert.Equal(size.Width, label.Width);
        Assert.False(label.Intersects(bar));
        Assert.False(label.Intersects(notice));
    }

    [Fact]
    public void ShortViewportUsesTheSideOfANoticeWhenNoVerticalSlotRemains()
    {
        var viewport = new DipRect(0, 0, 420, 120);
        var bar = new DipRect(0, 0, 420, 92);
        var notice = new DipRect(112, 92, 196, 28);
        var selection = new DipRect(170, 0, 120, 120);
        var label = CaptureChromeLayout.Label(viewport, selection, new(0, 0, 112, 28), bar, notice);
        AssertInside(viewport, label);
        Assert.Equal(112, label.Width);
        Assert.False(label.Intersects(bar));
        Assert.False(label.Intersects(notice));
    }

    [Fact]
    public void LabelCanUseAnExactGapBetweenTheBarAndNotice()
    {
        var viewport = new DipRect(0, 0, 330, 150);
        var bar = new DipRect(0, 0, 330, 80);
        var notice = new DipRect(0, 104, 330, 46);
        var label = CaptureChromeLayout.Label(viewport, viewport, new(0, 0, 320, 24), bar, notice);
        Assert.Equal(bar.Bottom, label.Y);
        Assert.Equal(notice.Y, label.Bottom);
    }

    [Theory]
    [InlineData(1, 65)]
    [InlineData(1.5, 194.0 / 3)]
    [InlineData(2, 65)]
    public void ProjectsClippedSelectionAndSeparatesTopEdgeChrome(double scale, double projectedHeight)
    {
        var display = new PixelRect(-2400, -1350, (int)(640 * scale), (int)(360 * scale));
        var capture = new PixelRect(display.X - 90, display.Y - 40, 90 + (int)(390 * scale), 40 + (int)(65 * scale));
        var viewport = new DipRect(0, 0, 640, 360);
        DipRect visible = CaptureChromeLayout.Project(display, capture, scale, scale);
        Assert.Equal(new DipRect(0, 0, 390, projectedHeight), visible);

        var labelSize = new DipRect(0, 0, 115, 24);
        var bar = CaptureChromeLayout.Toolbar(viewport, visible, new DipRect(0, 0, 460, 46), alignLeft: false);
        Assert.Equal(new DipRect(0, projectedHeight + 8, 460, 46), bar);
        Assert.True(CaptureChromeLayout.Label(viewport, visible, labelSize).Intersects(bar));

        var label = CaptureChromeLayout.Label(viewport, visible, labelSize, bar);
        var popup = CaptureChromeLayout.Popup(viewport, new DipRect(0, 0, 180, 120), new DipRect(430, 80, 28, 32), bar, label);
        Assert.False(label.Intersects(bar));
        Assert.False(popup.Intersects(bar));
        Assert.False(popup.Intersects(label));
        AssertInside(viewport, label);
        AssertInside(viewport, bar);
        AssertInside(viewport, popup);
        Assert.Equal(90 + (int)(390 * scale), capture.Width);
        Assert.Equal(40 + (int)(65 * scale), capture.Height);
    }

    [Theory]
    [InlineData(true, 0, 10, 184)]
    [InlineData(true, 0, 10, 0)]
    [InlineData(false, 290, 350, 184)]
    [InlineData(false, 290, 350, 0)]
    public void ShortViewportCanFitMenuBesideLabel(
        bool alignLeft, double x, double anchorX, double y)
    {
        var viewport = new DipRect(0, 0, 400, 240);
        var selection = new DipRect(x, y, 110, 56);
        var toolbar = CaptureChromeLayout.Toolbar(viewport, selection, new(0, 0, 390, 96), alignLeft);
        var label = CaptureChromeLayout.Label(viewport, selection, new(0, 0, 110, 24), toolbar);
        var anchor = new DipRect(anchorX, toolbar.Y + 6, 40, 34);
        double height = CaptureChromeLayout.PopupMaxHeight(viewport, toolbar, label);

        var popup = CaptureChromeLayout.Popup(viewport, new(0, 0, 200, height), anchor, toolbar, label);

        AssertInside(viewport, popup);
        Assert.False(popup.Intersects(toolbar));
        Assert.False(popup.Intersects(label));
        Assert.Equal(72, popup.Height);
        Assert.Equal(CaptureChromeLayout.Gap, y == 0 ? popup.Y - toolbar.Bottom : toolbar.Y - popup.Bottom);
    }

    [Fact]
    public void ClampsToFarEdgesAndUsesFreeSideForPopup()
    {
        var viewport = new DipRect(0, 0, 720, 380);
        var selection = new DipRect(660, 345, 60, 35);
        var bar = CaptureChromeLayout.Toolbar(viewport, selection, new DipRect(0, 0, 290, 44), alignLeft: true);
        var label = CaptureChromeLayout.Label(viewport, selection, new DipRect(0, 0, 96, 24), bar);
        var popup = CaptureChromeLayout.Popup(viewport, new DipRect(0, 0, 180, 130), new DipRect(683, 305, 30, 30), bar, label);
        Assert.Equal(720, bar.Right);
        Assert.Equal(720, label.Right);
        Assert.True(popup.Right <= bar.X);
        Assert.False(label.Intersects(bar));
        Assert.False(popup.Intersects(label));
        AssertInside(viewport, bar);
        AssertInside(viewport, label);
        AssertInside(viewport, popup);
    }

    [Fact]
    public void FullDisplayFallbackKeepsChromeInTheViewport()
    {
        var viewport = new DipRect(0, 0, 310, 205);
        var bar = CaptureChromeLayout.Toolbar(viewport, viewport, new DipRect(0, 0, 280, 72), alignLeft: false);
        var label = CaptureChromeLayout.Label(viewport, viewport, new DipRect(0, 0, 125, 24), bar);
        var popup = CaptureChromeLayout.Popup(viewport, new DipRect(0, 0, 150, 74), new DipRect(255, 40, 35, 30), bar, label);
        Assert.Equal(0, bar.Y);
        Assert.False(bar.Intersects(label));
        Assert.False(popup.Intersects(bar));
        Assert.False(popup.Intersects(label));
        AssertInside(viewport, bar);
        AssertInside(viewport, label);
        AssertInside(viewport, popup);
    }

    [Fact]
    public void TallMenuUsesItsScrollableAreaWithoutCoveringTheBarOrLabel()
    {
        var viewport = new DipRect(0, 0, 300, 280);
        var toolbar = new DipRect(0, 110, 290, 48);
        var label = new DipRect(0, 86, 110, 22);
        var anchor = new DipRect(246, 116, 40, 34);

        double height = CaptureChromeLayout.PopupMaxHeight(viewport, toolbar, label);
        Assert.Equal(114, height);
        var popup = CaptureChromeLayout.Popup(viewport, new DipRect(0, 0, 245, height), anchor, toolbar, label);
        Assert.Equal(toolbar.Bottom + CaptureChromeLayout.Gap, popup.Y);
        Assert.False(popup.Intersects(toolbar));
        Assert.False(popup.Intersects(label));
        AssertInside(viewport, popup);
    }

    [Theory]
    [InlineData(279.9, false)]
    [InlineData(280, true)]
    [InlineData(480, true)]
    public void WidthThresholdDoesNotDependOnSelection(double viewportWidth, bool fits) =>
        Assert.Equal(fits, CaptureChromeLayout.FitsExpanded(viewportWidth, expandedWidth: 280));

    [Theory]
    [InlineData(290, 400, false)]
    [InlineData(810, 1200, true)]
    [InlineData(480, 1200, false)]
    [InlineData(900, 500, true)]
    public void WideCustomLayoutsCanWrapBeforeCollapsing(double width, double row, bool expanded) =>
        Assert.Equal(expanded, CaptureChromeLayout.FitsExpanded(width, row));

    private static void AssertInside(DipRect viewport, DipRect item)
    {
        Assert.False(item.IsEmpty);
        Assert.InRange(item.X, 0, viewport.Width);
        Assert.InRange(item.Y, 0, viewport.Height);
        Assert.InRange(item.Right, 0, viewport.Width);
        Assert.InRange(item.Bottom, 0, viewport.Height);
    }
}
