using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
public sealed class PinSourceTextTests
{
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task CoveredTextRemainsExplicitlySeparateFromImageCopyAfterReopen(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        const string example = "555-0100";
        string? text = null;
        BitmapSource? image = null;
        var pins = new PinWindows
        {
            Remember = true,
            CopyText = value => text = value,
            CopyImage = (bitmap, _) => { image = bitmap; return Task.CompletedTask; }
        };
        void CheckCommands(PinWindow current)
        {
            text = null;
            image = null;
            var commands = current.ContextMenu!.Items.OfType<MenuItem>().ToArray();
            var copy = commands.Single(item => Equals(item.Header, Ui.CopyDisplayedPixelsCtrlC));
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(text);
            Assert.NotNull(image);
            byte[] pixel = new byte[4];
            image.CopyPixels(new Int32Rect(15, 15, 1, 1), pixel, 4, 0);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);

            var source = commands.SelectMany(item => item.Items.OfType<MenuItem>())
                .Single(item => AutomationProperties.GetAutomationId(item) == "PinCopySourceText");
            Assert.Contains(Ui.Chinese ? "遮盖" : "covered", (string)source.Header);
            Assert.Equal(source.Header, AutomationProperties.GetName(source));
            Assert.Contains("Ctrl+C", AutomationProperties.GetHelpText(source));
            Assert.DoesNotContain(example, AutomationProperties.GetHelpText(source));
            image = null;
            source.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(image);
            Assert.Equal(example, text);
        }
        try
        {
            var original = TextPin.Create(example, pins.Available);
            var pin = pins.Add(original.Image, NativeDesktop.CursorPosition(), text: original.Text);
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            var layer = editor.Layer;
            layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact,
                [new(0, 0), new(original.Image.PixelWidth, original.Image.PixelHeight)], Brushes.Black, 2, ""));
            pin.Dispatcher.InvokeAsync(() => editor.PinCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (editor.IsVisible && DateTime.UtcNow < deadline)
                pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(editor.IsVisible);
            CheckCommands(pin);
            pin.Close();
            pins.Reopen();
            var restored = Assert.IsType<PinWindow>(Assert.Single(pins.HideForCapture()));
            pins.RestoreAfterCapture([restored]);
            CheckCommands(restored);
        }
        finally { pins.CloseAll(); }
    });
}
