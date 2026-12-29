using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinThumbnailOutputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SelectingTheEntireDisplayedAreaReusesOnlyThosePixels(bool partial) => StaThread.Run(() =>
    {
        var source = new Whiteboard(300, 180, false).Create();
        var visible = partial ? PinRegion.Extract(source, new(10, 10, 64, 48)) : source;
        BitmapSource? sent = null;
        var pins = new PinWindows { Output = (_, image) => sent = image };
        var pin = new PinWindow(source, pins, null, 300 * 180);
        try
        {
            pin.Show();
            if (partial) pin.ShowThumbnail(visible);
            var choose = pin.Dispatcher.InvokeAsync(() =>
            {
                var dialog = Assert.Single(pin.OwnedWindows.OfType<PinRegion>());
                try
                {
                    var bar = ((DockPanel)dialog.Content).Children.OfType<WrapPanel>().First();
                    var button = bar.Children.OfType<Button>().Single(b => Equals(b.Content, Ui.Thumbnail));
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Click(pin.ContextMenu!.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
                .Single(item => Equals(item.Header, Ui.CropThumbnailOrExactSizeDialog)));
            Assert.True(choose.Task.IsCompletedSuccessfully, choose.Task.Exception?.ToString());
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            pin.Send(CaptureAction.Save);
            Assert.Same(visible, sent);
            pin.ToggleWholeThumbnail();
            Assert.Equal(partial, pin.Title.Contains(Ui.ThumbnailLabel, StringComparison.Ordinal));
        }
        finally { pin.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task ThumbnailCommandsShareOnlyCroppedPixelsUntilFullPinIsChosen(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        // After cropping to green, no default operation may receive the private red half.
        byte[] row = [0, 255, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 0, 0, 255, 255];
        var source = BitmapSource.Create(4, 2, 96, 96, PixelFormats.Bgra32, null, row.Concat(row).ToArray(), 16);
        source.Freeze();
        var sent = new List<(CaptureAction Action, BitmapSource Image)>();
        var pins = new PinWindows
        {
            Output = (action, image) => sent.Add((action, image)),
            CopyImage = (image, _) =>
            {
                sent.Add((CaptureAction.Copy, image));
                return Task.CompletedTask;
            }
        };
        var pin = new PinWindow(source, pins, null, 8);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            pin.Show();
            var commands = pin.ContextMenu!.Items.OfType<MenuItem>().ToArray();
            var imageMenu = commands.Single(item => Equals(item.Header, Ui.Chinese ? "图像与缩放" : "Image and zoom"));
            var restore = imageMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Ui.RestoreFullPin));
            var saveFull = imageMenu.Items.OfType<MenuItem>().Single(item =>
                Equals(item.Header, Ui.Chinese ? "另存完整贴图…" : "Save full pin as…"));
            Assert.Equal(Visibility.Collapsed, saveFull.Visibility);

            var whole = imageMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header,
                Ui.Chinese ? "整图缩略 · Shift+双击" : "Whole pin thumbnail · Shift+double-click"));
            Assert.Equal(Visibility.Visible, whole.Visibility);
            Click(whole);
            Assert.Equal(Visibility.Collapsed, whole.Visibility);
            Assert.Equal(Visibility.Visible, restore.Visibility);
            Assert.Equal(Visibility.Collapsed, saveFull.Visibility);
            string[] labels = [Ui.CopyDisplayedPixelsCtrlC, Ui.SaveDialog + " · Ctrl+S",
                Ui.QuickSaveToConfiguredFolder + " · Ctrl+Shift+S", Ui.Chinese ? "文字识别" : "Read text", Ui.Scan];
            foreach (string label in labels) Click(commands.Single(item => Equals(item.Header, label)));
            CaptureAction[] actions = [CaptureAction.Copy, CaptureAction.Save, CaptureAction.QuickSave,
                CaptureAction.Ocr, CaptureAction.Scan];
            Assert.Equal(actions, sent.Select(output => output.Action));
            Assert.All(sent, output => Assert.Same(source, output.Image));
            sent.Clear();

            var crop = PinRegion.Extract(source, new PixelRect(0, 0, 2, 2));
            pin.ShowThumbnail(crop);
            pin.ToggleWholeThumbnail();
            Assert.Equal(Visibility.Collapsed, whole.Visibility);
            Assert.Equal(Visibility.Visible, restore.Visibility);
            Assert.Equal(Visibility.Visible, saveFull.Visibility);
            string scope = Ui.Chinese ? "可见区域" : "visible region";
            var defaults = commands.Where(item => ((string)item.Header).Contains(scope, StringComparison.Ordinal)).ToArray();
            foreach (var item in defaults) Click(item);
            Assert.Equal(actions, sent.Select(output => output.Action));
            Assert.All(sent, output => Assert.Same(crop, output.Image));

            using (var png = CaptureOutput.EncodeClipboardPng(sent[0].Image)) CheckCrop(png);
            CaptureOutput.Save(sent[1].Image, new(Path.Combine(folder.FullName, "save.png")));
            CaptureOutput.QuickSave(sent[2].Image, "", new CapturePreferences(OutputNameTemplate: "quick",
                SaveDirectory: folder.FullName), DateTime.Today, default);
            foreach (string name in new[] { "save.png", "quick.png" })
            {
                using var stream = File.OpenRead(Path.Combine(folder.FullName, name));
                CheckCrop(stream);
            }

            var inner = PinRegion.Extract(crop, new PixelRect(1, 0, 1, 2));
            pin.ShowThumbnail(inner);
            Click(saveFull);
            Assert.Equal((CaptureAction.Save, source), sent[^1]);
            Click(defaults[0]);
            Assert.Equal((CaptureAction.Copy, inner), sent[^1]);
            Click(restore);
            Assert.Equal(Visibility.Visible, whole.Visibility);
            Assert.Equal(Visibility.Collapsed, saveFull.Visibility);
            Assert.Equal(Ui.CopyDisplayedPixelsCtrlC, defaults[0].Header);
            foreach (var item in defaults) Click(item);
            Assert.All(sent.TakeLast(5), output => Assert.Same(source, output.Image));
        }
        finally
        {
            pin.Close();
            folder.Delete(true);
        }
    });

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static void CheckCrop(Stream png)
    {
        var image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.Equal(2, image.PixelWidth);
        Assert.Equal(2, image.PixelHeight);
        var pixels = new byte[16];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 8, 0);
        Assert.All(pixels.Chunk(4), pixel => Assert.Equal(new byte[] { 0, 255, 0, 255 }, pixel));
    }
}
