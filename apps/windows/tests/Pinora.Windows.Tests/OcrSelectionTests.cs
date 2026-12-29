using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class OcrSelectionTests
{
    [Fact]
    public Task LateRecognitionCannotReplaceANewerSelection() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new OcrWindow(new Whiteboard(160, 100, false).Create(), false, _ => Assert.Fail());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<Recognition>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            window.ShowResult(new("first", "en-US", []));
            var pending = window.Recognize(async _ =>
            {
                started.SetResult();
                var result = await late.Task;
                finished.SetResult();
                return result;
            });
            StaThread.Until(() => started.Task.IsCompleted);
            Assert.True(window.Recognize(_ => late.Task).IsCompletedSuccessfully);
            window.StopRequest.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            StaThread.Until(() => pending.IsCompleted);
            Assert.True(pending.IsCompletedSuccessfully);
            Assert.Equal("first", window.Output);

            var retry = window.Recognize(_ => Task.FromResult(new Recognition("A B", "en-US", [
                new("A", new(0, 0, 10, 10)), new("B", new(20, 0, 10, 10))])));
            StaThread.Until(() => retry.IsCompleted);
            Assert.True(retry.IsCompletedSuccessfully);
            var area = new PixelRect(20, 0, 10, 10);
            window.Preview.Select(area);
            Assert.Equal("B", window.Output);
            late.SetResult(new("stale", "en-US", []));
            StaThread.Until(() => finished.Task.IsCompleted);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(area, window.Preview.Selection);
            Assert.Equal("B", window.Output);
        }
        finally
        {
            late.TrySetCanceled();
            window.Close();
        }
    });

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
            Assert.Contains(Ui.Chinese ? "选中词框" : "Selected word boxes", window.CopyScope.Text);
            Assert.Contains("2", window.CopyScope.Text);
            text.Select(1, 1);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("文", sent);
            Assert.Contains(Ui.Chinese ? "选中文字" : "Text selection", window.CopyScope.Text);
            Assert.Contains("1", window.CopyScope.Text);
            window.Preview.Select(new(80, 50, 10, 10));
            Assert.Empty(window.Output);
            Assert.False(translate.IsEnabled);
            Assert.Contains("0", window.CopyScope.Text);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("文", sent);
            window.Preview.Select(null);
            window.LayoutMode.SelectedIndex = 1;
            Assert.Equal("中文 Test", window.Output);
            Assert.Contains(Ui.Chinese ? "全文" : "Full text", window.CopyScope.Text);
            window.Preview.Select(new(1, 1, 1, 1));
            window.ShowResult(new("new", null, []));
            Assert.Null(window.Preview.Selection);
            Assert.Equal("new", window.Output);
            Assert.False(window.LayoutMode.IsEnabled);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ColumnScopeCountsCharactersAndLanguageHelpClearsOnSuccess() => StaThread.Run(() =>
    {
        var window = new OcrWindow(new Whiteboard(160, 100, false).Create(), false, _ => Assert.Fail("Unexpected translation"));
        try
        {
            window.ShowMissingLanguage();
            Assert.Equal(Visibility.Visible, window.LanguageSettings.Visibility);
            window.ShowResult(new("中 Test", "zh-CN", [
                new("中", new(0, 0, 10, 10), 0), new("Test", new(45, 0, 30, 10), 0)]));
            Assert.Equal(Visibility.Collapsed, window.LanguageSettings.Visibility);
            window.LayoutMode.SelectedIndex = (int)RecognitionLayout.Columns;
            Assert.Equal("中\tTest", window.Output);
            Assert.Contains("6", window.CopyScope.Text);
            window.Preview.Select(new(0, 0, 90, 20));
            Assert.Contains(Ui.Chinese ? "选中词框" : "Selected word boxes", window.CopyScope.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ScanSelectionDoesNotExpandWhitespaceToAllCodes() => StaThread.Run(() =>
    {
        string? sent = null;
        var window = new OcrWindow(new Whiteboard(160, 100, false).Create(), true, value => sent = value);
        try
        {
            var root = (DockPanel)window.Content;
            var translate = root.Children.OfType<WrapPanel>().Single().Children.OfType<Button>()
                .Single(b => Equals(b.Content, Ui.TranslateDialog));
            var text = root.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
            window.ShowResult(new("A😀 1\n\nB2", null, []));
            Assert.Contains(Ui.Chinese ? "全部扫码结果" : "All scan results", window.CopyScope.Text);
            text.Select(1, 2);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("😀", sent);
            Assert.Contains("1", window.CopyScope.Text);
            text.Select(3, 1);
            Assert.Equal(" ", window.Output);
            Assert.False(translate.IsEnabled);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("😀", sent);
            Assert.Contains("0", window.CopyScope.Text);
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
            Assert.Equal("中", TextCopy.Value(window.Input));
            window.Result.Text = "A 😀\r\nB";
            Assert.Equal("A 😀\r\nB", TextCopy.Value(window.Result));
            window.Result.Select(1, 5);
            Assert.Equal(" 😀\r\n", TextCopy.Value(window.Result));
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
