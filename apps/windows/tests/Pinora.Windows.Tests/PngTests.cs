using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class PngTests
{
    [Fact]
    public async Task CaptureWritesOpaquePngAtSourceResolutionAndReplacesConfirmedFile()
    {
        string folder = Directory.CreateTempSubdirectory("pinora-png-").FullName;
        string path = Path.Combine(folder, "test.png");
        try
        {
            await File.WriteAllTextAsync(path, "old file");
            await OnSta(() =>
            {
                CapturedFrame frame = new(new(-2, 10, 2, 1), [53, 90, 224, 0, 4, 84, 3, 255]);
                BitmapSource bitmap = FrameBitmap.Create(frame);
                Assert.True(bitmap.IsFrozen);
                CaptureOutput.Save(bitmap, path);

                using FileStream stream = File.OpenRead(path);
                PngBitmapDecoder decoder = new(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame decoded = Assert.Single(decoder.Frames);
                Assert.Equal(2, decoded.PixelWidth);
                Assert.Equal(1, decoded.PixelHeight);
                byte[] actual = new byte[8];
                new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0).CopyPixels(actual, 8, 0);
                Assert.Equal([53, 90, 224, 255, 4, 84, 3, 255], actual);
            });
            Assert.Equal(path, Assert.Single(Directory.GetFiles(folder)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task FailedCommitRemovesTempFileAndLeavesDestinationAlone()
    {
        string folder = Directory.CreateTempSubdirectory("pinora-png-fail-").FullName;
        string path = Directory.CreateDirectory(Path.Combine(folder, "target.png")).FullName;
        try
        {
            await OnSta(() =>
            {
                BitmapSource bitmap = FrameBitmap.Create(new(new(0, 0, 1, 1), [0, 0, 0, 0]));
                Assert.Throws<UnauthorizedAccessException>(() => CaptureOutput.Save(bitmap, path));
            });
            Assert.Empty(Directory.GetFiles(folder));
            Assert.True(Directory.Exists(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static Task OnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread thread = new(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
