using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinCapacityRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FullPinSetKeepsTheUnchangedCropForSaveOrCancel(bool save) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var previous = Enumerable.Range(0, 12)
                .Select(_ => pins.Add(new Whiteboard(32, 24, false).Create(), point)).ToArray();
            pins.HideAll();
            Assert.Equal(0, pins.Available);
            var pixels = new byte[64 * 48 * 4];
            new Random(32).NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            var source = BitmapSource.Create(64, 48, 96, 96, PixelFormats.Bgra32, null, pixels, 64 * 4);
            source.Freeze();
            int saves = 0;
            var controller = new CaptureController(pins, (_, _) => { })
            {
                ShowSaveDialog = dialog =>
                {
                    saves++;
                    dialog.FileName = Path.Combine(folder.FullName, "crop.png");
                    return true;
                }
            };
            controller.Recent.Configure(true, 5);
            string? status = null;
            BitmapSource? crop = null;
            var dispatcher = Dispatcher.CurrentDispatcher;
            var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            watchdog.Tick += (_, _) => controller.Cancel();
            var inspect = dispatcher.InvokeAsync(() =>
            {
                var editor = PresentationSource.CurrentSources.OfType<HwndSource>()
                    .Where(s => s.Dispatcher == dispatcher).Select(s => s.RootVisual)
                    .OfType<EditorWindow>().Single();
                status = editor.Status.Text;
                crop = editor.Layer.FlattenAsync(default).GetAwaiter().GetResult();
                if (save) editor.SaveCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else editor.Close();
            }, DispatcherPriority.ApplicationIdle);
            watchdog.Start();
            try
            {
                var selection = new Selection(new(0, 0, 64, 48), point, CaptureAction.Pin) { FromDesktop = true };
                var delivery = controller.Deliver(selection, source, default);
                StaThread.Until(() => delivery.IsCompleted);
                delivery.GetAwaiter().GetResult();
                Assert.True(inspect.Task.IsCompletedSuccessfully, inspect.Task.Exception?.Message);
            }
            finally { watchdog.Stop(); }

            Assert.Same(source, crop);
            Assert.Contains(Ui.Chinese ? "贴图失败" : "Pin failed", status);
            Assert.Contains(Ui.Chinese ? "复制或保存" : "copy or save", status);
            Assert.Equal(save ? 1 : 0, saves);
            pins.ShowAll();
            Assert.All(previous, pin => Assert.True(pin.IsVisible));
            Assert.Equal(0, pins.Available);
            if (!save)
            {
                Assert.Empty(folder.GetFiles());
                Assert.Empty(controller.Recent.Entries);
                return;
            }
            Assert.Equal(Ui.Save, Assert.Single(controller.Recent.Entries).Output);
            using var stream = Assert.Single(folder.GetFiles()).OpenRead();
            var png = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var decoded = new FormatConvertedBitmap(Assert.Single(png.Frames), PixelFormats.Bgra32, null, 0);
            Assert.Equal((64, 48), (decoded.PixelWidth, decoded.PixelHeight));
            var actual = new byte[pixels.Length];
            decoded.CopyPixels(actual, 64 * 4, 0);
            Assert.Equal(pixels, actual);
        }
        finally
        {
            pins.CloseAll();
            folder.Delete(true);
        }
    });
}
