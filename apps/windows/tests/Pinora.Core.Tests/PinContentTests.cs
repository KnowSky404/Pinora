using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class PinContentTests
{
    [Fact]
    public void PreserveColorFormatsAndRejectOutOfRangeText()
    {
        var rgb = new PixelColor(17, 170, 255);
        Assert.Equal(rgb, PinContent.Color(" #1af "));
        Assert.Equal(rgb, PinContent.Color("#11AAff"));
        Assert.Equal(rgb, PinContent.Color("RGB(17, 170, 255)"));
        Assert.Null(PinContent.Color("rgb(17,170,256)"));
        Assert.Null(PinContent.Color("123"));
        Assert.Equal("abc\n中文", PinContent.DisplayText(" abc\r\n中文 "));
        Assert.Throws<InvalidDataException>(() => PinContent.DisplayText(new string('x', 4097)));
        Assert.Throws<InvalidDataException>(() => PinContent.DisplayText(string.Join('\n', Enumerable.Repeat("a", 129))));
    }

    [Fact]
    public void LegacyBottomRightAndRleTargaAreDecodedInBgraOrder()
    {
        byte[] data = [0,0,2,0,0,0,0,0,0,0,0,0,2,0,2,0,24,16,255,255,255,255,0,0,0,255,0,0,0,255];
        var image = Targa.Decode(data, 4, default);
        Assert.Equal(new byte[] { 0,0,255,255,0,255,0,255,255,0,0,255,255,255,255,255 }, image.Pixels);
        Assert.Throws<InvalidDataException>(() => Targa.Decode(data, 3, default));
        byte[] rle = [0,0,10,0,0,0,0,0,0,0,0,0,3,0,1,0,32,8,129,0,127,255,48,0,255,15,0,200];
        Assert.Equal(new byte[] {0,127,255,48,0,127,255,48,255,15,0,200}, Targa.Decode(rle, 3, default).Pixels);
        for (int n = 0; n < rle.Length; n++)
            Assert.Throws<InvalidDataException>(() => Targa.Decode(rle[..n], 3, default));
        rle[18] = 131;
        Assert.Throws<InvalidDataException>(() => Targa.Decode(rle, 3, default));
    }

    [Fact]
    public void PaletteAndAssociatedAlphaRespectInputBounds()
    {
        byte[] indexed = [0,1,1,1,0,1,0,24,0,0,0,0,1,0,1,0,8,0,1,2,3,1];
        Assert.Equal(new byte[] {1,2,3,255}, Targa.Decode(indexed, 1, default).Pixels);
        indexed[^1] = 0;
        Assert.Throws<InvalidDataException>(() => Targa.Decode(indexed, 1, default));
        byte[] extended = [0,0,2,0,0,0,0,0,0,0,0,0,1,0,1,0,32,8,64,32,0,128,
            239,1,..new byte[492],4,22,0,0,0,0,0,0,0,.."TRUEVISION-XFILE.\0"u8];
        Assert.Equal(new byte[] {128,64,0,128}, Targa.Decode(extended, 1, default).Pixels);
    }

    [Fact]
    public void A1R5G5B5AppliesDeclaredAlphaToBothPixelsAndPalette()
    {
        byte[] direct = [0,0,2,0,0,0,0,0,0,0,0,0,2,0,1,0,16,1,31,0,0,252];
        byte[] indexed = [0,1,1,0,0,2,0,16,0,0,0,0,2,0,1,0,8,1,31,0,0,252,0,1];
        byte[] expected = [255,0,0,0,0,0,255,255];
        Assert.Equal(expected, Targa.Decode(direct, 2, default).Pixels);
        Assert.Equal(expected, Targa.Decode(indexed, 2, default).Pixels);
        direct[17] = 0;
        Assert.Equal(255, Targa.Decode(direct, 2, default).Pixels[3]);
        byte[] extended = [..direct,239,1,..new byte[492],3,22,0,0,0,0,0,0,0,.."TRUEVISION-XFILE.\0"u8];
        Assert.Equal(expected, Targa.Decode(extended, 2, default).Pixels);
    }

    [Fact]
    public void IsolateIconAndRejectInvalidTiffOrDib()
    {
        byte[] icons = [0,0,1,0,2,0, 1,1,0,0,1,0,8,0,1,0,0,0,38,0,0,0,
            2,2,0,0,1,0,32,0,1,0,0,0,39,0,0,0, 10,20];
        byte[] selected = PinContent.Icon(icons);
        Assert.Equal(23, selected.Length);
        Assert.Equal(20, selected[^1]);
        Assert.Equal(22, selected[18]);
        Assert.Throws<InvalidDataException>(() => PinContent.Icon(icons[..^1]));
        Assert.Throws<InvalidDataException>(() => PinContent.FirstTiffPage([73,73,42,0,255,255,255,255,..new byte[8]]));
        Assert.Throws<InvalidDataException>(() => PinContent.BitmapFile(new byte[68]));
    }
}
