using System.Windows;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class OcrSelectionTests
{
    [Fact]
    public Task SelectionControlsTranslationAndResetsOnRetry() => StaThread.Run(() =>
    {
        string? sent = null;
        var window = new OcrWindow(new Whiteboard(160, 100, false).Create(), false, input => sent = input);
        try
        {
            var root = (DockPanel)window.Content;
            var buttons = root.Children.OfType<WrapPanel>().Single().Children.OfType<Button>();
            var translate = buttons.Single(b => Equals(b.Content, Ui.TranslateDialog));
            var text = root.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
            window.ShowResult(new("中文\r\nTest", "zh-CN", [
                new("中", new(0, 0, 10, 10), 0), new("文", new(11, 0, 10, 10), 0),
                new("Test", new(0, 20, 30, 10), 1)]));
            Assert.Null(sent);
            window.Preview.Select(new(0, 0, 23, 10));
            Assert.Equal("中文", window.Output);
            text.Select(1, 1);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("文", sent);
            window.Preview.Select(new(80, 50, 10, 10));
            Assert.Empty(window.Output);
            Assert.False(translate.IsEnabled);
            window.Preview.Select(null);
            window.LayoutMode.SelectedIndex = 1;
            Assert.Equal("中文 Test", window.Output);
            window.Preview.Select(new(1, 1, 1, 1));
            window.ShowResult(new("new", null, []));
            Assert.Null(window.Preview.Selection);
            Assert.Equal("new", window.Output);
            Assert.False(window.LayoutMode.IsEnabled);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task TranslationCountsUtf8AndCopiesSelectedSourceOrResult() => StaThread.Run(() =>
    {
        var window = new TranslationWindow(new(), "中文");
        try
        {
            Assert.Contains("6 /", window.Bytes.Text);
            window.Input.Select(0, 1);
            Assert.Equal("中", TranslationWindow.CopyValue(window.Input));
            window.Result.Text = "English";
            window.Result.Select(1, 3);
            Assert.Equal("ngl", TranslationWindow.CopyValue(window.Result));
            window.Input.Text = new string('中', 11000);
            Assert.False(window.Send.IsEnabled);
            Assert.Empty(window.Result.Text);
            window.Input.Text = new string('a', 32768);
            Assert.True(window.Send.IsEnabled);
            Assert.False(window.Cancel.IsEnabled);
        }
        finally { window.Close(); }
    });
}
