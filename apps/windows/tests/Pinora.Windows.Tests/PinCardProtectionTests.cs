using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinCardProtectionTests
{
    private static PinWindow Card(PinWindows pins)
    {
        var card = TextPin.Create("#fff", pins.Available);
        return pins.Add(card.Image, NativeDesktop.CursorPosition(), text: card.Text, color: card.Color);
    }

    private static void Command(PinWindow pin, string name) =>
        pin.ContextMenu!.Items.OfType<MenuItem>().SelectMany(section => section.Items.OfType<MenuItem>())
            .Single(item => Equals(item.Header, name)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static EditorWindow Editor(PinWindow pin)
    {
        pin.EditPin();
        return Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Annotate(PinWindow pin)
    {
        var editor = Editor(pin);
        var layer = editor.Layer;
        layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact, [new(10, 10), new(50, 50)], Brushes.Black, 2, ""));
        pin.Dispatcher.InvokeAsync(() => Click(editor.PinCommand));
        StaThread.Until(() => !editor.IsVisible);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(pin.Snapshot().Image));
    }

    private static byte[] Pixel(BitmapSource image)
    {
        byte[] pixel = new byte[4];
        image.CopyPixels(new Int32Rect(25, 25, 1, 1), pixel, 4, 0);
        return pixel;
    }

    private static void Edit(PinWindow pin, Action<StackPanel, TextBox, Button> act)
    {
        // Close the modal editor on every path, including an unexpected control tree.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        var deadline = DateTime.UtcNow.AddSeconds(5);
        ExceptionDispatchInfo? failure = null;
        bool visited = false;
        timer.Tick += (_, _) =>
        {
            if (pin.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsVisible) is not { } dialog)
            {
                if (DateTime.UtcNow > deadline) pin.Close();
                return;
            }
            timer.Stop();
            try
            {
                var panel = Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(dialog.Content).Content);
                act(panel, panel.Children.OfType<TextBox>().Single(),
                    panel.Children.OfType<Button>().Single(b => Equals(b.Content, Ui.Apply)));
                visited = true;
            }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            finally { if (dialog.IsVisible) dialog.Close(); }
        };
        timer.Start();
        try { Command(pin, Ui.EditColorDialog); }
        finally { timer.Stop(); }
        failure?.Throw();
        Assert.True(visited);
    }

    [Theory]
    [InlineData("#fff")]
    [InlineData("#FFFFFF")]
    [InlineData("rgb(255,255,255)")]
    public Task EquivalentColorKeepsMarkedPixelsAndSource(string value) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = Card(pins);
            Annotate(pin);
            var before = pin.Snapshot();
            var crop = new CroppedBitmap(before.Image, new Int32Rect(60, 5, 40, 40));
            pin.ShowThumbnail(crop);
            Edit(pin, (_, input, apply) =>
            {
                input.Text = value;
                Assert.True(apply.IsEnabled);
                Click(apply);
            });
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(pin.Snapshot().Image));
            Assert.Same(before.Image, pin.Snapshot().Image);
            Assert.Equal("#fff", pin.Snapshot().Text);
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            var editor = Editor(pin);
            Assert.NotNull(editor.Layer.Hit(new(25, 25)));
            editor.Close();
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task EquivalentColorAndResetPreserveTheWholePinThumbnail() => StaThread.Run(() =>
    {
        BitmapSource? sent = null;
        var pins = new PinWindows { Output = (_, image) => sent = image };
        try
        {
            var pin = Card(pins);
            Annotate(pin);
            var original = pin.Snapshot().Image;
            pin.ToggleWholeThumbnail();
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            Edit(pin, (_, input, apply) =>
            {
                input.Text = "rgb(255,255,255)";
                Click(apply);
            });
            Command(pin, Ui.ResetOrientation);
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            pin.Send(CaptureAction.Save);
            Assert.Same(original, sent);
            pin.ToggleWholeThumbnail();
            Assert.DoesNotContain(Ui.ThumbnailLabel, pin.Title);
            var editor = Editor(pin);
            Assert.NotNull(editor.Layer.Hit(new(25, 25)));
            editor.Close();
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task ResetWithoutRotationKeepsEditableMarks() => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = Card(pins);
            Annotate(pin);
            Command(pin, Ui.ResetOrientation);
            var editor = Editor(pin);
            Assert.NotNull(editor.Layer.Hit(new(25, 25)));
            editor.Close();
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task WarningFitsNearTheBottomAndCommandsRemainReachableInSmallWindows() => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        var pins = new PinWindows();
        try
        {
            var pin = Card(pins);
            Annotate(pin);
            var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
            NativeDesktop.PlaceWindow(new WindowInteropHelper(pin).Handle,
                new PixelRect(work.X + 10, work.Bottom - 100, 160, 100));
            Edit(pin, (panel, input, apply) =>
            {
                var dialog = Window.GetWindow(input)!;
                var handle = new WindowInteropHelper(dialog).Handle;
                Assert.NotEmpty(AutomationProperties.GetName(input));
                input.Text = "#234";
                dialog.UpdateLayout();
                dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var bounds = PinDesktop.Bounds(handle)!.Value;
                Assert.Equal(bounds, bounds.Intersect(work));
                var warning = panel.Children.OfType<CheckBox>().Single();
                Assert.True(warning.IsVisible);
                Assert.False(apply.IsEnabled);
                dialog.SizeToContent = SizeToContent.Manual;
                dialog.Height = 180;
                dialog.UpdateLayout();
                var scroll = Assert.IsType<ScrollViewer>(dialog.Content);
                var cancel = panel.Children.OfType<Button>().Single(b => b.IsCancel);
                cancel.BringIntoView();
                StaThread.Until(() => scroll.VerticalOffset > 0);
                Assert.True(cancel.TranslatePoint(new Point(0, cancel.ActualHeight), scroll).Y <= scroll.ActualHeight + 1);
            });
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", true)]
    public Task ReplacingMarkedCardsRequiresExplicitConsentEvenAfterReopen(string language, bool reopen) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        string? copied = null;
        var pins = new PinWindows { Remember = true, CopyText = text => copied = text };
        try
        {
            var pin = Card(pins);
            Annotate(pin);
            if (reopen)
            {
                pin.Close();
                pins.Reopen();
                pin = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
                pins.RestoreAfterCapture([pin]);
            }
            var before = pin.Snapshot();
            pin.ShowThumbnail(new CroppedBitmap(before.Image, new Int32Rect(60, 5, 40, 40)));
            Edit(pin, (panel, input, apply) =>
            {
                var confirm = panel.Children.OfType<CheckBox>().Single();
                Assert.False(confirm.IsVisible);
                input.Text = "rgb(256,0,0)";
                Assert.False(apply.IsEnabled);
                Click(apply);
                Assert.True(panel.IsVisible);
                input.Text = "#f00";
                Assert.True(confirm.IsVisible);
                Assert.False(confirm.IsChecked);
                Assert.False(apply.IsEnabled);
                Assert.False(apply.IsDefault);
                string warning = Assert.IsType<TextBlock>(confirm.Content).Text;
                Assert.Equal(warning, AutomationProperties.GetName(confirm));
                Assert.Contains(Ui.Chinese ? "永久" : "permanently", warning);
                Assert.Contains(Ui.Chinese ? "标注" : "annotations", warning);
                Click(apply);
                Assert.True(panel.IsVisible);
                confirm.IsChecked = true;
                Assert.True(apply.IsEnabled);
                input.Text = "#0f0";
                Assert.False(confirm.IsChecked);
                Assert.False(apply.IsEnabled);
                Assert.Contains(panel.Children.OfType<Button>(), button => button.IsCancel);
                // Leave without applying. The driver closes the window.
            });
            Assert.Same(before.Image, pin.Snapshot().Image);
            Assert.Equal("#fff", pin.Snapshot().Text);
            Assert.Contains(Ui.ThumbnailLabel, pin.Title);
            var editor = Editor(pin);
            Assert.Equal(!reopen, editor.Layer.Hit(new(25, 25)) != null);
            editor.Close();

            Edit(pin, (panel, input, apply) =>
            {
                input.Text = "#f00";
                var confirm = panel.Children.OfType<CheckBox>().Single();
                Assert.False(confirm.IsChecked);
                confirm.IsChecked = true;
                Assert.True(apply.IsEnabled);
                Assert.False(apply.IsDefault);
                Click(apply);
            });
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(pin.Snapshot().Image));
            Assert.Equal("#FF0000", pin.Snapshot().Text);
            Assert.Equal(new PixelColor(255, 0, 0), pin.Snapshot().Color);
            Command(pin, Ui.CopyLabel + SampleFormat.Hex);
            Assert.Equal("#FF0000", copied);
            var cleared = Editor(pin);
            Assert.Null(cleared.Layer.Hit(new(25, 25)));
            cleared.Close();
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PlainCardCanChangeImmediatelyButMatchingPixelsDoNotHideEditableMarks(bool applyEmpty) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        try
        {
            var pin = Card(pins);
            if (applyEmpty)
            {
                var editor = Editor(pin);
                Assert.False(editor.Layer.HasMarks);
                pin.Dispatcher.InvokeAsync(() => Click(editor.PinCommand));
                StaThread.Until(() => !editor.IsVisible);
            }
            Edit(pin, (panel, input, apply) =>
            {
                input.Text = "#000";
                Assert.False(panel.Children.OfType<CheckBox>().Single().IsVisible);
                Assert.True(apply.IsEnabled && apply.IsDefault);
                Click(apply);
            });
            Assert.Equal("#000000", pin.Snapshot().Text);
            Annotate(pin);
            Assert.True(TextPin.IsSolidCard(pin.Snapshot().Image, new(0, 0, 0)));
            Edit(pin, (panel, input, apply) =>
            {
                input.Text = "#fff";
                Assert.True(panel.Children.OfType<CheckBox>().Single().IsVisible);
                Assert.False(apply.IsEnabled);
            });
            var reopened = Editor(pin);
            Assert.NotNull(reopened.Layer.Hit(new(25, 25)));
            reopened.Close();
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task ResetPreservesFiltersAndOnlyRestoresActualOrientationChanges() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pins = new PinWindows();
        try
        {
            var pin = Card(pins);
            Annotate(pin);
            BitmapSource Displayed()
            {
                BitmapSource? output = null;
                pins.Output = (_, image) => output = image;
                pin.Send(CaptureAction.Save);
                return Assert.IsAssignableFrom<BitmapSource>(output);
            }
            void Change(string command)
            {
                Command(pin, command);
                StaThread.Until(() => pin.Title != Ui.PinoraWorkingDialog);
            }

            Change(Ui.Grayscale);
            var gray = Displayed();
            Change(Ui.ResetOrientation);
            Assert.Same(gray, Displayed());
            var crop = new CroppedBitmap(gray, new Int32Rect(60, 5, 40, 40));
            pin.ShowThumbnail(crop);
            Change(Ui.ResetOrientation);
            Assert.Same(crop, Displayed());
            Assert.Contains(Ui.Gray, pin.Title);
            Change(Ui.RotateRightR);
            var rotated = Displayed();
            Assert.Equal(100, rotated.PixelWidth);
            Assert.Equal(160, rotated.PixelHeight);
            Edit(pin, (_, input, apply) =>
            {
                input.Text = "rgb(255,255,255)";
                Click(apply);
            });
            Assert.Same(rotated, Displayed());
            Change(Ui.ResetOrientation);
            Assert.Equal(160, Displayed().PixelWidth);
            Assert.Equal(Pixel(gray), Pixel(Displayed()));
            Change(Ui.FlipHorizontallyH);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Pixel(Displayed()));
            Change(Ui.ResetOrientation);
            Assert.Equal(Pixel(gray), Pixel(Displayed()));
            Assert.Contains(Ui.Gray, pin.Title);
        }
        finally { pins.CloseAll(); }
    });
}
