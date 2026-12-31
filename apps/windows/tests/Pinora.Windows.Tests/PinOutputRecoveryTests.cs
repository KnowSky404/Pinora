using System.Globalization;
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
public sealed class PinOutputRecoveryTests
{
    // Deliver opens the editor modally. Run on its dispatcher and fail cleanly if a second dialog opens.
    private static void Recover(CaptureController controller, Selection selection, BitmapSource source,
        Action<EditorWindow> interact)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        bool timedOut = false;
        watchdog.Tick += (_, _) =>
        {
            timedOut = true;
            controller.Stop();
        };
        var visit = dispatcher.InvokeAsync(() =>
        {
            var editor = PresentationSource.CurrentSources.OfType<HwndSource>()
                .Where(s => s.Dispatcher == dispatcher).Select(s => s.RootVisual)
                .OfType<EditorWindow>().Single();
            try { interact(editor); }
            catch
            {
                controller.Stop();
                throw;
            }
        }, DispatcherPriority.ApplicationIdle);
        watchdog.Start();
        try
        {
            var task = controller.Deliver(selection, source, default);
            StaThread.Until(() => task.IsCompleted);
            Assert.False(timedOut);
            Assert.True(visit.Task.IsCompletedSuccessfully, visit.Task.Exception?.Message);
            task.GetAwaiter().GetResult();
        }
        finally { watchdog.Stop(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(true, true)]
    public Task FullPinSetKeepsTheUnchangedCropForSaveOrCancel(bool save, bool failStyles = false) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var previous = Enumerable.Range(0, 12)
                .Select(_ => pins.Add(new Whiteboard(32, 24, false).Create(), point)).ToArray();
            previous[0].Hide();
            previous[1].Topmost = false;
            previous[^1].WindowState = WindowState.Maximized;
            Assert.True(previous[^1].Topmost);
            var stack = PinDesktop.Stack();
            var visible = previous.Skip(1).OrderByDescending(p => stack[new WindowInteropHelper(p).Handle]).ToArray();
            Assert.Equal(0, pins.Available);
            var pixels = new byte[64 * 48 * 4];
            new Random(32).NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            var source = BitmapSource.Create(64, 48, 96, 96, PixelFormats.Bgra32, null, pixels, 64 * 4);
            source.Freeze();
            int saves = 0, styleWrites = 0;
            var styleFailure = new IOException();
            var controller = new CaptureController(pins, (_, _) => { })
            {
                Preferences = new() { RememberStyles = failStyles },
                StylesChanged = _ => { styleWrites++; return Task.FromException(styleFailure); },
                ShowSaveDialog = dialog =>
                {
                    Assert.All(previous, p => Assert.Equal(p == previous[1], p.IsVisible));
                    saves++;
                    dialog.FileName = Path.Combine(folder.FullName, "crop.png");
                    return true;
                }
            };
            controller.Recent.Configure(true, 5);
            var selection = new Selection(new(0, 0, 64, 48), point, CaptureAction.Pin) { FromDesktop = true };
            void Open() => Recover(controller, selection, source, editor =>
            {
                Assert.All(previous, p => Assert.Equal(p == previous[1], p.IsVisible));
                Assert.Same(source, editor.Layer.FlattenAsync(default).GetAwaiter().GetResult());
                Assert.Contains(Ui.Chinese ? "贴图失败" : "Pin failed", editor.Status.Text);
                Assert.Contains(Ui.Chinese ? "复制或保存" : "copy or save", editor.Status.Text);
                Assert.Empty(controller.Recent.Entries);
                if (save) editor.SaveCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else editor.Close();
            });
            if (failStyles) Assert.Same(styleFailure, Assert.Throws<IOException>(Open));
            else Open();
            Assert.Equal(failStyles ? 1 : 0, styleWrites);
            Assert.Equal(save ? 1 : 0, saves);
            Assert.Equal(WindowState.Maximized, previous[^1].WindowState);
            Assert.Equal<Window>(visible, pins.HideForCapture());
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

    [Theory]
    [InlineData("zh-CN", null, null, true)]
    [InlineData("en-US", "Ctrl+KeyC", null, false)]
    [InlineData("zh-CN", "Alt+KeyS", "Ctrl+KeyS", false)]
    [InlineData("en-US", "Ctrl+KeyS", "Ctrl+KeyC", true)]
    public Task CancelingDirectSaveExplainsRecoveryAndKeepsExactlyOneCopyOnRetry(
        string locale, string? capture, string? pin, bool retry) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var folder = Directory.CreateTempSubdirectory();
        var pins = new PinWindows();
        try
        {
            int saves = 0;
            var controller = new CaptureController(pins, (_, error) => throw error)
            {
                Preferences = new(null, CustomShortcut: capture, PinBinding: pin),
                ShowSaveDialog = dialog =>
                {
                    if (++saves == 1) return false;
                    dialog.FileName = Path.Combine(folder.FullName, "retry.png");
                    return true;
                }
            };
            controller.Recent.Configure(true, 5);
            var source = new Whiteboard(64, 48, false).Create();
            var selection = new Selection(new(0, 0, 64, 48), default, CaptureAction.Save);
            Recover(controller, selection, source, editor =>
            {
                Assert.Same(source, editor.Layer.FlattenAsync(default).GetAwaiter().GetResult());
                string hint = editor.Status.Text;
                Assert.Contains(Ui.Chinese ? "已取消另存" : "Save canceled", hint);
                Assert.Contains(Ui.Chinese ? "截图仍在编辑器中" : "capture is still open", hint);
                Assert.Contains(Ui.Chinese ? "复制" : "copy", hint);
                Assert.Contains(Ui.Chinese ? "重新另存" : "save it again", hint);
                Assert.Equal(capture != "Ctrl+KeyC" && pin != "Ctrl+KeyC", hint.Contains("Ctrl+C"));
                Assert.Equal(capture != "Ctrl+KeyS" && pin != "Ctrl+KeyS", hint.Contains("Ctrl+S"));
                Assert.Empty(folder.GetFiles());
                Assert.Empty(controller.Recent.Entries);
                if (retry) editor.SaveCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else editor.Close();
            });
            Assert.Equal(retry ? 2 : 1, saves);
            if (retry)
            {
                Assert.Equal(Ui.Save, Assert.Single(controller.Recent.Entries).Output);
                using var stream = Assert.Single(folder.GetFiles()).OpenRead();
                var png = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var frame = Assert.Single(png.Frames);
                Assert.Equal((64, 48), (frame.PixelWidth, frame.PixelHeight));
            }
            else
            {
                Assert.Empty(folder.GetFiles());
                Assert.Empty(controller.Recent.Entries);
            }
        }
        finally
        {
            pins.CloseAll();
            folder.Delete(true);
        }
    });

    [Fact]
    public Task OnePixelOverBudgetKeepsTheCaptureAndTheAnimation() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            // Reuse a frozen frame to exercise the real pixel budget without allocating 23 full images.
            var point = NativeDesktop.CursorPosition();
            var frame = new Whiteboard(1000, 1000, false).Create();
            var step = new GifStep(new(0, 0, 1000, 1000), 60000, 0, false);
            var animation = new Animation(Enumerable.Repeat(frame, 23).ToArray(),
                new(1000, 1000, null, Enumerable.Repeat(step, 23).ToArray(), 0, 4, false), [1, 2, 3, 4]);
            var previous = pins.Add(frame, point, animation);
            Assert.Equal(999_999, pins.Available);
            var controller = new CaptureController(pins, (_, _) => { });
            var selection = new Selection(new(0, 0, 1000, 1000), point, CaptureAction.Pin);
            var crop = new Whiteboard(1000, 1000, true).Create();
            Recover(controller, selection, crop, editor =>
            {
                Assert.Same(crop, editor.Layer.FlattenAsync(default).GetAwaiter().GetResult());
                editor.Close();
            });
            Assert.True(previous.IsVisible);
            Assert.Same(animation, previous.Snapshot().Animation);
            Assert.Single(pins.Entries());
            Assert.Equal(999_999, pins.Available);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true, "stop")]
    [InlineData(false, true, "style-error")]
    public Task SaveReturnsToOneEditorAndRemembersStylesOnceWhenEnabled(
        bool failed, bool remember, string exit = "cancel") => StaThread.Run(() =>
    {
        int saves = 0;
        var writes = new List<Dictionary<string, AnnotationPreset>>();
        var error = new InvalidOperationException("Style write failed");
        var controller = new CaptureController(new PinWindows(), (_, _) => { })
        {
            Preferences = new() { RememberStyles = remember },
            ShowSaveDialog = _ =>
            {
                saves++;
                if (failed) throw new IOException();
                return false;
            },
            StylesChanged = styles =>
            {
                writes.Add(styles);
                return exit == "style-error" ? Task.FromException(error) : Task.CompletedTask;
            }
        };
        controller.Recent.Configure(true, 5);

        var selection = new Selection(new(0, 0, 64, 48), default, CaptureAction.Save);
        void Open() => Recover(controller, selection, new Whiteboard(64, 48, false).Create(), editor =>
        {
            editor.ToolButton(MarkTool.Pencil).IsChecked = true;
            editor.Stroke.Value = 9;
            if (exit == "stop") controller.Stop();
            else controller.Cancel();
        });
        if (exit == "style-error") Assert.Same(error, Assert.Throws<InvalidOperationException>(Open));
        else Open();

        Assert.Equal(1, saves);
        Assert.Empty(controller.Recent.Entries);
        if (remember && exit != "stop") Assert.Equal(9, Assert.Single(writes)["Pencil"].Width);
        else Assert.Empty(writes);
    });

    [Fact]
    public Task CancelledOrStoppedCaptureCannotOpenAPin() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var controller = new CaptureController(pins, (_, _) => { });
            var source = new Whiteboard(64, 48, false).Create();
            var selection = new Selection(new(0, 0, 64, 48), NativeDesktop.CursorPosition(), CaptureAction.Pin);
            Assert.True(controller.Deliver(selection, source, new(true)).IsCanceled);
            Assert.Empty(pins.Entries());
            Assert.True(controller.Deliver(selection, source, default).IsCompletedSuccessfully);
            Assert.Single(pins.Entries());
            controller.Stop();
            Assert.True(controller.Deliver(selection, source, default).IsCompletedSuccessfully);
            Assert.Single(pins.Entries());
        }
        finally { pins.CloseAll(); }
    });
}
