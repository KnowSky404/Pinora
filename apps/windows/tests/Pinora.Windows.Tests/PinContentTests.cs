using System.IO;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class PinContentTests
{
    [Fact]
    public Task ColorAndTextKeepOriginalCopyValue() => StaThread.Run(() =>
    {
        const string text = " Hello\r\n世界 ";
        var pin = TextPin.Create(text, 500000);
        Assert.Equal(text, pin.Text);
        Assert.True(pin.Image.IsFrozen);
        Assert.Null(pin.Color);
        var card = TextPin.Create("#abc", 16000);
        Assert.Equal(new PixelColor(170,187,204), card.Color);
        Assert.Equal(160, card.Image.PixelWidth);
        Assert.Equal(100, card.Image.PixelHeight);
        Assert.Throws<InvalidDataException>(() => TextPin.Create("#abc", 15999));
    });

    [Fact]
    public Task DecodeClipboardDibFirstTiffPageAndPngIcon() => StaThread.Run(() =>
    {
        var source = new Whiteboard(16, 16, false).Create();
        foreach (BitmapEncoder encoder in new BitmapEncoder[] { new TiffBitmapEncoder(), new BmpBitmapEncoder(), new PngBitmapEncoder() })
        {
            using var stream = new MemoryStream();
            encoder.Frames.Add(BitmapFrame.Create(source));
            if (encoder is TiffBitmapEncoder)
                encoder.Frames.Add(BitmapFrame.Create(new Whiteboard(32, 32, false).Create()));
            encoder.Save(stream);
            byte[] data = stream.ToArray();
            if (encoder is BmpBitmapEncoder)
                data = PinContent.BitmapFile(data.AsSpan(14));
            if (encoder is PngBitmapEncoder)
                data = [0,0,1,0,1,0,16,16,0,0,1,0,32,0,..BitConverter.GetBytes(data.Length),22,0,0,0,..data];
            var pin = ImageImport.Decode(data, 256, default);
            Assert.Equal(16, pin.Image.PixelWidth);
            Assert.True(pin.Image.IsFrozen);
        }
    });
}
