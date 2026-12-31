using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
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
                var panel = Assert.IsType<StackPanel>(dialog.Content);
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
}
