using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class EditingTests(ITestOutputHelper log)
{
    private static BitmapSource WhiteImage()
    {
        var bytes = new byte[64 * 48 * 4];
        Array.Fill(bytes, (byte)255);
        return FrameBitmap.Create(new CapturedFrame(new(-16, 4, 64, 48), bytes));
    }

    [Fact]
    public Task DirectCropMatchesCompositionAcrossOffsetsGapsAndOverlaps() => StaThread.Run(() =>
    {
        var frame = new CapturedFrame(new(-5, -2, 5, 4), Enumerable.Range(0, 80).Select(i => (byte)i).ToArray());
        var other = new CapturedFrame(new(1, 0, 1, 1), [3, 4, 5, 0]);
        var overlap = new CapturedFrame(new(-2, 0, 1, 1), [7, 8, 9, 0]);
        void Compare(CapturedFrame[] frames, PixelRect box)
        {
            var expected = FrameCrop.Compose(frames, box);
            var crop = FrameBitmap.Crop(frames, box);
            Assert.True(crop.IsFrozen);
            Assert.Equal(PixelFormats.Bgr32, crop.Format);
            Assert.Equal((box.Width, box.Height), (crop.PixelWidth, crop.PixelHeight));
            var bytes = new byte[expected.Pixels.Length];
            crop.CopyPixels(bytes, expected.Stride, 0);
            Assert.Equal(expected.Pixels.ToArray(), bytes);
        }
        Compare([frame, other], new(-4, -1, 3, 3));
        Compare([frame], new(-1, 1, 1, 1));
        Compare([frame, other], new(-3, -1, 5, 3));
        Compare([frame, overlap], frame.Bounds);
        Compare([overlap, frame], overlap.Bounds);
    });

    [Fact]
    public Task LargeCropAvoidsAnIntermediateManagedPixelArray() => StaThread.Run(() =>
    {
        var frame = new CapturedFrame(new(0, 0, 1920, 1080), new byte[1920 * 1080 * 4]);
        CapturedFrame[] frames = [frame];
        PixelRect area = new(100, 100, 1600, 900);
        _ = FrameBitmap.Crop(frames, area);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var baseline = FrameBitmap.Create(FrameCrop.Compose(frames, area));
        long middle = GC.GetAllocatedBytesForCurrentThread();
        var output = FrameBitmap.Crop(frames, area);
        long end = GC.GetAllocatedBytesForCurrentThread();
        log.WriteLine($"Managed crop bytes: compose {middle - start}, direct {end - middle}");
        Assert.True(end - middle < CapturedFrame.ByteCount(area));
        GC.KeepAlive(baseline);
        GC.KeepAlive(output);
    });

    [Fact]
    public Task LargePinRotationUsesBoundedInputAndIncludesLastPartialBand() => StaThread.Run(() =>
    {
        const int width = 1920, height = 1080;
        var bytes = new byte[width * height * 4];
        bytes[^4] = 71;
        bytes[^1] = 255;
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
        source.Freeze();
        long start = GC.GetAllocatedBytesForCurrentThread();
        var output = PinWindow.Transform(source, new(1, false, false, false), default);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        log.WriteLine($"Managed pin rotation bytes: {allocated}");
        Assert.True(allocated < bytes.Length + 2 * 1024 * 1024);
        Assert.Equal((height, width), (output.PixelWidth, output.PixelHeight));
        var pixel = new byte[4];
        output.CopyPixels(new Int32Rect(0, width - 1, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 71, 0, 0, 255 }, pixel);
    });

    [Fact]
    public Task GifSteppingPausesWrapsAndUsesTheLegacyRateRange() => StaThread.Run(() =>
    {
        var first = WhiteImage();
        var second = WhiteImage();
        var image = new Image { Source = first };
        var step = new GifStep(new(0, 0, 64, 48), 100, 0, false);
        var plan = new GifPlan(64, 48, 0, [step, step], 0, 0, false);
        var player = new PinPlayback(new Animation([first, second], plan, []), image);
        player.Step(-1);
        Assert.True(player.Paused);
        Assert.Same(second, image.Source);
        player.Step(1);
        Assert.Same(first, image.Source);
        player.Toggle();
        Assert.False(player.Paused);
        player.ChangeRate(1);
        Assert.Equal(1.25, player.Rate);
        for (int i = 0; i < 12; i++) player.ChangeRate(1);
        Assert.Equal(4, player.Rate);
        for (int i = 0; i < 12; i++) player.ChangeRate(-1);
        Assert.Equal(.25, player.Rate);
    });

    [Fact]
    public Task IconCommandsKeepNamesAndOptionsCanBeReopened() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(WhiteImage(), (_, _, _) => Task.FromResult(false));
        var pin = new PinWindow(WhiteImage(), new PinWindows(), null, 64 * 48);
        try
        {
            foreach (var button in editor.Commands.Children.OfType<Button>().Concat(
                         new[] { editor.Undo, editor.Redo, editor.OptionsButton, editor.ExportButton }))
            {
                if (AutomationProperties.GetAutomationId(button).StartsWith("AnnotationGroup-", StringComparison.Ordinal))
                    Assert.IsType<Grid>(button.Content);
                else
                    Assert.Single(Assert.IsType<TextBlock>(button.Content).Text);
                Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(button)));
                if (AutomationProperties.GetAutomationId(button) == "AnnotationAction-magnifier")
                {
                    Assert.False(button.IsEnabled);
                    Assert.StartsWith(AutomationProperties.GetName(button) + " · ", Assert.IsType<string>(button.ToolTip));
                }
                else Assert.Equal(button.ToolTip, AutomationProperties.GetName(button));
                Assert.Equal(button.ToolTip, AutomationProperties.GetHelpText(button));
                Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(button));
            }
            static void CheckTextMenu(ItemCollection items)
            {
                foreach (var entry in items)
                {
                    if (entry is Separator) continue;
                    var item = Assert.IsType<MenuItem>(entry);
                    Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(item.Header)));
                    Assert.Null(item.Icon);
                    CheckTextMenu(item.Items);
                }
            }
            var menu = pin.ContextMenu!;
            Assert.Contains(menu.Items.Cast<object>(), entry => entry is Separator);
            CheckTextMenu(menu.Items);
            menu.Resources["Surface"] = Brushes.Beige;
            Assert.Same(Brushes.Beige, menu.Background);
            editor.Resources["EditorCanvas"] = Brushes.Black;
            Assert.Same(Brushes.Black, editor.Viewport.Background);
            editor.Resources["EditorCanvas"] = Brushes.White;
            Assert.Same(Brushes.White, editor.Viewport.Background);
            Assert.Equal(Visibility.Visible, editor.Options.Visibility);
            editor.OptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Visibility.Collapsed, editor.Options.Visibility);
            editor.OptionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Visibility.Visible, editor.Options.Visibility);
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Visibility.Visible, editor.ExportOptions.Visibility);
        }
        finally
        {
            pin.Close();
            editor.Close();
        }
    });

    [Fact]
    public async Task RedactionAndHistoryUseOriginalPixelsAndExportAnOpaqueImage()
    {
        Task<BitmapSource>? export = null;
        await StaThread.Run(() =>
        {
            var layer = new AnnotationLayer(WhiteImage());
            var mark = layer.Create(MarkTool.Redact, [new(8, 8), new(24, 24)], Brushes.Red, 3, "");
            layer.Add(MarkTool.Redact, mark);
            layer.Erase(new Point(12, 12));
            layer.Undo();
            layer.Redo();
            layer.Undo();
            export = layer.FlattenAsync(CancellationToken.None);
        });
        BitmapSource result = await export!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(result.IsFrozen);
        Assert.Equal(64, result.PixelWidth);
        Assert.Equal(48, result.PixelHeight);
        byte[] pixel = new byte[4];
        result.CopyPixels(new Int32Rect(12, 12, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
        result.CopyPixels(new Int32Rect(7, 7, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PixelEffectsUsePriorMarksAndSupportUndo(bool blur)
    {
        var layer = new AnnotationLayer(WhiteImage());
        layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact, [new(0, 0), new(16, 32)], Brushes.Blue, 1, ""));
        var kind = blur ? MarkTool.Blur : MarkTool.Mosaic;
        await layer.ApplyEffect(kind, new Rect(8, 8, 16, 16), 16, false, default);
        static byte Sample(BitmapSource image, int x)
        {
            var pixel = new byte[4];
            image.CopyPixels(new Int32Rect(x, 12, 1, 1), pixel, 4, 0);
            return pixel[0];
        }
        var rendered = await layer.FlattenAsync(default);
        Assert.InRange(Sample(rendered, 10), (byte)127, (byte)129);
        Assert.Equal(0, Sample(rendered, 7));
        Assert.Equal(255, Sample(rendered, 24));
        Assert.Throws<InvalidOperationException>(() => layer.Erase(new Point(3, 3)));
        layer.Undo();
        Assert.Equal(0, Sample(await layer.FlattenAsync(default), 10));
        layer.Redo();
        Assert.Equal(Sample(rendered, 10), Sample(await layer.FlattenAsync(default), 10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            layer.ApplyEffect(kind, new Rect(8, 8, 16, 16), 8, true, new(true)));
        layer.Erase(new Point(10, 10));
        layer.Erase(new Point(3, 3));
        Assert.Equal(255, Sample(await layer.FlattenAsync(default), 10));
    }

    [Fact]
    public Task RemovingAnEarlierStepNeverDuplicatesRemainingLabels() => StaThread.Run(() =>
    {
        var layer = new AnnotationLayer(WhiteImage());
        foreach (int x in new[] { 10, 32, 54 })
            layer.Add(MarkTool.Number, layer.Create(MarkTool.Number, [new(x, 20)], Brushes.Red, 2, ""));
        layer.Erase(new(32, 20));
        Assert.Equal(4, layer.NextNumber);
        layer.Undo();
        Assert.Equal(4, layer.NextNumber);
        layer.Redo();
        layer.Erase(new(54, 20));
        Assert.Equal(2, layer.NextNumber);
        layer.Undo();
        Assert.Equal(4, layer.NextNumber);
    });

    [Fact]
    public Task EditorZoomPreservesPhysicalScaleAcrossMonitorChanges() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(WhiteImage(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var surface = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            foreach (var (index, expected) in new[] { (1, 0.5), (2, 1.0), (3, 2.0) })
            {
                editor.Zoom.SelectedIndex = index;
                foreach (var dpi in new[] { new DpiScale(1, 1), new DpiScale(1.5, 1.5), new DpiScale(2, 2),
                    new DpiScale(1.25, 1.5), new DpiScale(1, 1) })
                {
                    editor.UpdateZoom(dpi);
                    var scale = Assert.IsType<ScaleTransform>(surface.LayoutTransform);
                    Assert.Equal(expected, scale.ScaleX * dpi.DpiScaleX, 8);
                    Assert.Equal(expected, scale.ScaleY * dpi.DpiScaleY, 8);
                }
            }
            editor.Zoom.SelectedIndex = 0;
            var fit = Assert.IsType<ScaleTransform>(surface.LayoutTransform);
            Assert.Equal(fit.ScaleX, fit.ScaleY);
            Assert.InRange(fit.ScaleX, double.Epsilon, 1.0);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task EditorAndSettingsLoadAndAllMarksAreUndoable() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(WhiteImage(), (_, _, _) => Task.FromResult(false));
        var preferences = new PreferencesWindow(new(), _ => { });
        try
        {
            editor.Show();
            preferences.Show();
            var buttons = editor.Commands.Children.OfType<RadioButton>().ToArray();
            Assert.Equal(Enum.GetValues<MarkTool>().Length, buttons.Length);
            foreach (var tool in Enum.GetValues<MarkTool>())
            {
                var button = editor.ToolButton(tool);
                Assert.Contains(button, buttons);
                Assert.Equal($"AnnotationTool{tool}", AutomationProperties.GetAutomationId(button));
                Assert.Equal(Pinora.App.Ui.Choice(tool.ToString()), AutomationProperties.GetName(button));
                Assert.Equal(AutomationProperties.GetName(button), button.ToolTip);
                Assert.Equal(button.ToolTip, AutomationProperties.GetHelpText(button));
                Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(button));
                button.IsChecked = true;
                Assert.Single(buttons, item => item.IsChecked == true);
                Assert.Empty(Assert.IsType<AnnotationSurface>(editor.Stage.Child).Children.OfType<TextBox>());
            }
            foreach (MarkTool tool in Enum.GetValues<MarkTool>().Except([MarkTool.Select, MarkTool.Eraser, MarkTool.Blur, MarkTool.Mosaic, MarkTool.Magnify]))
            {
                var layer = editor.Layer;
                layer.Add(tool, layer.Create(tool, [new(3, 3), new(38, 30)], Brushes.Red, 3, "Test"));
                Assert.False(layer.CanRedo);
                layer.Undo();
                Assert.False(layer.CanUndo);
                Assert.True(layer.CanRedo);
            }
        }
        finally
        {
            preferences.Close();
            editor.Close();
        }
    });

    [Fact]
    public Task BlankCanvasValidatesLimitsAndKeepsPngAlpha() => StaThread.Run(() =>
    {
        Assert.False(new Whiteboard(8193, 1, false).IsValid);
        Assert.False(new Whiteboard(8192, 8192, true).IsValid);
        var clear = new Whiteboard(2, 1, true).Create();
        var pixels = new byte[8];
        using var png = CaptureOutput.EncodeClipboardPng(clear);
        var decoded = new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        new FormatConvertedBitmap(decoded.Frames[0], PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 8, 0);
        Assert.All(pixels, value => Assert.Equal(0, value));
        FrameBitmap.OnWhite(clear).CopyPixels(pixels, 8, 0);
        Assert.Equal(255, pixels[0]);
        Assert.Equal(255, pixels[1]);
        Assert.Equal(255, pixels[2]);
        new Whiteboard(2, 1, false).Create().CopyPixels(pixels, 8, 0);
        Assert.All(pixels, value => Assert.Equal(255, value));
    });

    [Fact]
    public Task ClipboardCarriesBitmapAndReadablePngAtTheSameResolution() => StaThread.Run(() =>
    {
        var image = WhiteImage();
        using var bytes = CaptureOutput.EncodeClipboardPng(image);
        var data = CaptureOutput.PrepareClipboard(image, bytes);
        Assert.True(data.ContainsImage());
        Assert.Equal(image.PixelWidth, data.GetImage()!.PixelWidth);
        var stream = Assert.IsAssignableFrom<Stream>(data.GetData("PNG", false));
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var decoded = Assert.Single(decoder.Frames);
        Assert.Equal(image.PixelHeight, decoded.PixelHeight);
        Assert.Equal(image.PixelWidth, decoded.PixelWidth);
    });

    [Fact]
    public Task JpegCanBeReplacedAndUnknownExtensionsAreRejected() => StaThread.Run(() =>
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "sample.JPEG");
            var image = WhiteImage();
            var stopwatch = Stopwatch.StartNew();
            for (int index = 0; index < 30; index++)
                CaptureOutput.Save(image, new(file, Overwrite: true), 85);
            log.WriteLine($"30 JPEG saves at 64x48: {stopwatch.Elapsed.TotalMilliseconds:F1} ms.");
            Assert.Throws<InvalidOperationException>(() => CaptureOutput.Save(image, new(file + ".txt")));
            Assert.Single(folder.GetFiles());
            using var stream = File.OpenRead(file);
            var decoder = new JpegBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.Equal(64, Assert.Single(decoder.Frames).PixelWidth);
        }
        finally
        {
            folder.Delete(true);
        }
    });

    [Fact]
    public async Task LateResultsCannotReplaceARetry()
    {
        var stale = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            OcrWindow.RunWithTimeout(_ => stale.Task, CancellationToken.None, TimeSpan.FromMilliseconds(80)));
        string current = await OcrWindow.RunWithTimeout(_ => Task.FromResult("retry"), default, TimeSpan.FromSeconds(2));
        stale.SetResult("stale");
        Assert.Equal("retry", current);
    }

    [Fact]
    public async Task OfflineOcrHandlesBlankInputOrReportsMissingLanguages()
    {
        var engine = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        byte[] pixels = new byte[256 * 120 * 4];
        Array.Fill(pixels, (byte)255);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task<string> recognition = Pinora.Platform.Windows.LocalOcr.RecognizeAsync(pixels, 256, 120, timeout.Token);
        if (engine == null)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => recognition);
            log.WriteLine("Windows OCR language missing. Verified failure path only.");
            return;
        }

        Assert.Empty(await recognition);
        string language = Assert.IsType<string>(engine.RecognizerLanguage.LanguageTag);
        var result = await Pinora.Platform.Windows.LocalOcr.ReadAsync(pixels, 256, 120, language, timeout.Token);
        Assert.Empty(result.Words);
        Assert.Equal(language, result.Language);
        log.WriteLine("Windows OCR recognized a synthetic blank image with default and explicit languages.");
    }

    [Fact]
    public async Task OcrDistinguishesTimeoutFromExplicitCancellation()
    {
        using var cancel = new CancellationTokenSource();
        static async Task<string> Slow(CancellationToken token)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return "late";
        }

        await Assert.ThrowsAsync<TimeoutException>(() =>
            OcrWindow.RunWithTimeout(Slow, CancellationToken.None, TimeSpan.FromMilliseconds(100)));
        var pending = OcrWindow.RunWithTimeout(Slow, cancel.Token, TimeSpan.FromSeconds(10));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal("ready", await OcrWindow.RunWithTimeout(_ => Task.FromResult("ready"),
            CancellationToken.None, TimeSpan.FromSeconds(10)));
    }
}
