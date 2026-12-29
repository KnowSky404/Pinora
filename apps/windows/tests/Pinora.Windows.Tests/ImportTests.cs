using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class ImportTests
{
    [Fact]
    public Task GifDisposalAndFallbackAreBounded() => StaThread.Run(() =>
    {
        byte[] data = Convert.FromBase64String(
            "R0lGODlhBAADAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwECAAAh+QQECgAAACwAAAAABAADAAAICAABCBxIUGBAACH5BA0UAAIALAEAAQABAAEAgf8AAAAA/wAAAAAAAAgEAAMEBAAh+QQFHgACACwBAAEAAgABAIH/AAAAgAAAAAAAAAAIBQABBAgIADs=");
        var imported = ImageImport.Decode([.. data, 1, 2], 1000, default);
        var animation = Assert.IsType<Animation>(imported.Animation);
        Assert.Equal(data, animation.Original);
        Assert.Equal(3, animation.Frames.Length);
        Assert.All(animation.Frames, frame => Assert.True(frame.IsFrozen));
        static byte[] Pixel(BitmapSource source, int x)
        {
            byte[] pixel = new byte[4];
            source.CopyPixels(new Int32Rect(x, 1, 1, 1), pixel, 4, 0);
            return pixel;
        }
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(imported.Image, 1));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(animation.Frames[1], 1));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(animation.Frames[2], 1));
        Assert.Equal(new byte[] { 0, 128, 0, 255 }, Pixel(animation.Frames[2], 2));
        var fallback = ImageImport.Decode(data, 12, default);
        Assert.True(fallback.FirstOnly);
        Assert.Null(fallback.Animation);
        Assert.Equal(Pixel(imported.Image, 1), Pixel(fallback.Image, 1));
        var pins = new PinWindows();
        try
        {
            pins.Add(imported.Image, new(0, 0), animation);
            Assert.Equal(24_000_000L - 36 - (data.Length + 3) / 4, pins.Available);
            var hidden = pins.HideForCapture();
            pins.RestoreAfterCapture(hidden);
        }
        finally
        {
            pins.CloseAll();
        }
        Assert.Equal(24_000_000L, pins.Available);
    });

    [Fact]
    public Task ReadOnlyImportReleasesFilesAndValidatesPixels() => StaThread.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var extension in new[] { ".jpg", ".png" })
            {
                string path = Path.Combine(folder.FullName, "sample" + extension);
                CaptureOutput.Save(new Whiteboard(20, 30, false).Create(), new(path));
                var bytes = ImageImport.ReadFile(path);
                var pin = ImageImport.Decode(bytes, 600, default);
                File.Delete(path);
                Assert.Equal(20, pin.Image.PixelWidth);
                Assert.Equal(30, pin.Image.PixelHeight);
                Assert.True(pin.Image.IsFrozen);
                Assert.Throws<InvalidDataException>(() => ImageImport.Decode(bytes, 599, default));
            }
            Assert.Throws<InvalidDataException>(() => ImageImport.Decode([1, 2, 3], 1000, default));
            Assert.Throws<OperationCanceledException>(() => ImageImport.Decode([], 1000, new(true)));
        }
        finally
        {
            folder.Delete(true);
        }
    });
}
