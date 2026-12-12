using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class PinSnapTests
{
    [Fact]
    public void AlignClosestEdgesWithoutPullingDistantWindows()
    {
        PixelRect work = new(-1920, -100, 1920, 1080);
        PixelRect box = new(-1916, -97, 200, 100);
        Assert.Equal(new(-1920, -100, 200, 100), PinSnap.Align(box, work, [], 8));
        Assert.Equal(new(-1918, -100, 200, 100), PinSnap.Align(box, work, [new(-1718,-90,80,100)], 8));
        Assert.Equal(box, PinSnap.Align(box, work, [new(-1717,500,80,200)], 2));
        Assert.Equal(new(-200, 880, 200, 100), PinSnap.Align(new(-204,879,200,100), work, [], 8));
    }
}
