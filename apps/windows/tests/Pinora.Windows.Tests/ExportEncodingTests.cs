using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ExportEncodingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OpenEditorKeepsEncodingButUsesTheLatestSaveLocation(bool quick) => StaThread.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        var before = folder.CreateSubdirectory("before");
        var after = folder.CreateSubdirectory("after");
        int filter = 0;
        var controller = new CaptureController(new PinWindows(), (_, error) => throw error)
        {
            Preferences = new(Format: "jpeg", JpegQuality: 37, SaveDirectory: before.FullName),
            ShowSaveDialog = dialog =>
            {
                Assert.False(dialog.OverwritePrompt);
                Assert.False(dialog.AddToRecent);
                filter = dialog.FilterIndex;
                dialog.FileName = Path.Combine(after.FullName, "current.jpg");
                return true;
            }
        };
        var pixels = new byte[64 * 48 * 3];
        new Random(11).NextBytes(pixels);
        var source = BitmapSource.Create(64, 48, 96, 96, PixelFormats.Bgr24, null, pixels, 64 * 3);
        source.Freeze();
        var editor = controller.RecoveryEditor(new(new(0, 0, 64, 48), default, CaptureAction.QuickSave), source);
        try
        {
            editor.Show();
            controller.Preferences = new(Format: "webp", JpegQuality: 99, SaveDirectory: after.FullName,
                OutputNameTemplate: "current");
            Assert.Contains("JPEG", editor.ExportSummary.Text);
            Assert.Contains("37", editor.ExportSummary.Text);
            var button = quick ? editor.QuickSaveCommand : editor.SaveCommand;
            editor.Dispatcher.InvokeAsync(() => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (editor.IsVisible && DateTime.UtcNow < deadline)
                editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(editor.Accepted);
            Assert.Equal(quick ? 0 : 2, filter);
            Assert.Empty(before.GetFiles());
            var output = Assert.Single(after.GetFiles());
            Assert.Equal("current.jpg", output.Name);
            string expected = Path.Combine(folder.FullName, "expected.jpg");
            CaptureOutput.Save(source, new(expected), 37);
            Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(output.FullName));
        }
        finally
        {
            if (editor.IsVisible) editor.Close();
            folder.Delete(true);
        }
    });

    [Theory]
    [InlineData("png", "")]
    [InlineData("png", "#123456")]
    [InlineData("jpeg", "")]
    [InlineData("webp", "")]
    public Task QuickSaveMatchesEditorSummaryAndLeavesTheSourceUntouched(string format, string matte) => StaThread.Run(() =>
    {
        var source = new Whiteboard(64, 48, true).Create();
        var preferences = new CapturePreferences(Format: format, JpegQuality: 95);
        var outputs = new List<(CaptureAction Action, BitmapSource Image)>();
        var editor = new EditorWindow(source, (action, image, _) =>
        {
            outputs.Add((action, image));
            return Task.FromResult(false);
        }, preferences);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            editor.Show();
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.Radius.Text = "6";
            editor.Edge.Text = "2";
            editor.Shadow.Text = "3";
            editor.Matte.Text = matte;
            Assert.Contains("74 × 58 px", editor.ExportSummary.Text);
            editor.Dispatcher.InvokeAsync(() => editor.QuickSaveCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (outputs.Count == 0 && DateTime.UtcNow < deadline)
                editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var (action, bitmap) = Assert.Single(outputs);
            Assert.Equal(CaptureAction.QuickSave, action);
            Assert.Equal((64, 48), (source.PixelWidth, source.PixelHeight));
            Assert.Equal(0, Center(source)[3]);
            Assert.Equal((74, 58), (bitmap.PixelWidth, bitmap.PixelHeight));
            string path = CaptureOutput.QuickSave(bitmap, folder.FullName, preferences, DateTime.Now, default);
            if (format == "webp")
            {
                var bytes = File.ReadAllBytes(path);
                Assert.True(bytes.AsSpan(8, 8).SequenceEqual("WEBPVP8L"u8));
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(21));
                Assert.Equal(74u, (bits & 0x3fff) + 1);
                Assert.Equal(58u, ((bits >> 14) & 0x3fff) + 1);
                Assert.Equal(0, Center(bitmap)[3]);
                return;
            }

            using var file = File.OpenRead(path);
            var image = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Single();
            Assert.Equal((74, 58), (image.PixelWidth, image.PixelHeight));
            byte[] pixel = Center(image);
            if (format == "jpeg")
            {
                Assert.Equal(255, pixel[3]);
                Assert.All(pixel.Take(3), value => Assert.InRange(value, (byte)245, byte.MaxValue));
            }
            else if (matte.Length == 0) Assert.Equal(0, pixel[3]);
            else Assert.Equal(new byte[] { 86, 52, 18, 255 }, pixel);
        }
        finally
        {
            editor.Close();
            folder.Delete(true);
        }
    });

    private static byte[] Center(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        bgra.CopyPixels(new Int32Rect(image.PixelWidth / 2, image.PixelHeight / 2, 1, 1), pixel, 4, 0);
        return pixel;
    }
}
