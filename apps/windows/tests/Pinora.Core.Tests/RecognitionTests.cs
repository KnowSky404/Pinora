using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class RecognitionTests
{
    [Fact]
    public void CjkGapsRespectSupplementaryCharactersAndMixedScriptSpacing()
    {
        Assert.Equal("截图𠀀格式， JPEG  or PNG", Recognition.NormalizeLine("  截  图 𠀀　格 式 ， JPEG  or PNG  "));
        Assert.Equal("OCR 2.0  中文", Recognition.NormalizeLine("OCR 2.0  中 文"));
        Assert.Empty(Recognition.NormalizeLine("  "));
    }

    [Fact]
    public void WordBoxesRoundOutwardsAndClipAtPhysicalBoundaries()
    {
        Assert.Equal(new PixelRect(0, 2, 6, 8), Recognition.ClipWord(-1.2, 2.3, 6.5, 10, 10, 10));
        Assert.Null(Recognition.ClipWord(double.NaN, 0, 1, 1, 10, 10));
        Assert.Null(Recognition.ClipWord(10, 0, 1, 1, 10, 10));
        Assert.Null(Recognition.ClipWord(2, 2, -1, 1, 10, 10));
        Assert.False(Recognition.Fits(8193, 1));
        Assert.False(Recognition.Fits(4096, 4097));
        Assert.True(Recognition.Fits(4096, 4096));
    }
}
