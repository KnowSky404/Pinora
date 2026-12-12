using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class RegionDragTests
{
    private static readonly PixelRect Desktop = new(-100, -25, 200, 125);
    private static readonly PixelRect Original = new(-20, 0, 40, 40);

    [Fact]
    public void MoveAcrossOriginPreservesSizeAndStaysInsideDesktop()
    {
        var drag = new RegionDrag(Original, new(0, 20), Desktop, 6);
        Assert.Equal(new PixelRect(60, -25, 40, 40), drag.At(new(200, -100)));
        Assert.Equal(Original, drag.At(drag.Origin));
    }

    [Fact]
    public void CornerAndEdgeResizeKeepOppositeEdgesAndAtLeastOnePixel()
    {
        var drag = new RegionDrag(Original, new(-19, 0), Desktop, 6);
        Assert.Equal(new PixelRect(-55, -12, 75, 52), drag.At(new(-55, -12)));
        Assert.Equal(new PixelRect(19, 39, 1, 1), drag.At(new(25, 50)));
        drag = drag with { Origin = new(19, 20) };
        Assert.Equal(new PixelRect(-20, 0, 51, 40), drag.At(new(30, 0)));
    }

    [Fact]
    public void PressOutsideStartsNewInclusiveSelection()
    {
        var drag = new RegionDrag(Original, new(-21, -2), Desktop, 6);
        Assert.Equal(new PixelRect(-21, -2, 25, 3), drag.At(new(3, 0)));
    }
}
