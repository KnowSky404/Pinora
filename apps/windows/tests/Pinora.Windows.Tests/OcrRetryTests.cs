using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class OcrRetryTests
{
    [Theory]
    [InlineData(false, "cancel", "new")]
    [InlineData(false, "language", "")]
    [InlineData(true, "escape", "new")]
    [InlineData(true, "error", "")]
    [InlineData(true, "timeout", "new")]
    public Task RetryPreservesSelectionUntilSuccess(bool scan, string failure, string replacement) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string? sent = null;
        var window = new OcrWindow(new Whiteboard(160, 100, false).Create(), scan, value => sent = value);
        try
        {
            var root = (DockPanel)window.Content;
            var buttons = root.Children.OfType<WrapPanel>().Single().Children.OfType<Button>();
            var copy = buttons.Single(b => Equals(b.Content, Ui.CopyText));
            var translate = buttons.Single(b => Equals(b.Content, Ui.TranslateDialog));
            var text = root.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
            var status = root.Children.OfType<TextBlock>().Single(b => b != window.CopyScope);

            if (scan) window.ShowResult(new("AB 1\n\nCD", null, []));
            else
            {
                // Build the ScrollViewer template before checking the preview's inherited state.
                var size = new Size(window.Width, window.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
                Assert.True(window.Preview.IsMeasureValid);
                window.ShowResult(new("AB CD", "en-US", [
                    new("AB", new(0, 0, 20, 10)), new("CD", new(50, 0, 20, 10))]));
                window.LayoutMode.SelectedIndex = (int)RecognitionLayout.Columns;
                window.Preview.Select(new(0, 0, 25, 10));
                Assert.Equal("AB", text.Text);
            }
            bool blank = failure == "timeout";
            text.Select(blank ? 2 : 1, 1);
            (string, string, PixelRect?, int) Selection() =>
                (text.Text, text.SelectedText, window.Preview.Selection, window.LayoutMode.SelectedIndex);
            var original = Selection();

            var read = new TaskCompletionSource<Recognition>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retry = window.Recognize(token => read.Task.WaitAsync(token));
            Assert.Equal(original, Selection());
            Assert.False(text.IsEnabled);
            if (!scan) Assert.False(window.Preview.IsEnabled);
            Assert.False(window.LayoutMode.IsEnabled);
            Assert.False(copy.IsEnabled);
            Assert.False(translate.IsEnabled);
            Assert.Equal(Visibility.Visible, window.StopRequest.Visibility);
            Assert.Equal(scan ? Ui.ScanningLocallyDialog : Ui.RecognizingLocallyDialog, status.Text);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(sent);

            if (failure == "escape")
            {
                // Loaded sees the pending scan and never starts another decoder.
                window.Show();
                StaThread.Until(() => window.IsLoaded);
                Escape(repeat: false);
            }
            else if (failure == "cancel") window.StopRequest.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else read.SetException(failure switch
            {
                "language" => new MissingOcrLanguageException(),
                "timeout" => new TimeoutException(),
                _ => new InvalidOperationException()
            });
            Wait(retry);
            if (failure == "escape") Escape(repeat: true);
            Assert.Equal(original, Selection());
            Assert.Contains(Ui.Chinese ? "上次结果" : "previous result", status.Text);
            if (!scan) Assert.Contains("en-US", status.Text);
            Assert.Equal(failure == "language" ? Visibility.Visible : Visibility.Collapsed, window.LanguageSettings.Visibility);
            Assert.True(text.IsEnabled);
            if (!scan) Assert.True(window.Preview.IsEnabled);
            Assert.Equal(!scan, window.LayoutMode.IsEnabled);
            Assert.Equal(!blank, copy.IsEnabled);
            Assert.Equal(!blank, translate.IsEnabled);
            translate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(blank ? null : "B", sent);

            Wait(window.Recognize(_ => Task.FromResult(new Recognition(replacement, null, []))));
            Assert.Null(window.Preview.Selection);
            Assert.Empty(text.SelectedText);
            Assert.Equal(replacement, window.Output);
            Assert.Equal(Visibility.Collapsed, window.LanguageSettings.Visibility);
            Assert.Equal(replacement.Length > 0, copy.IsEnabled);
            Assert.Equal(replacement.Length > 0, translate.IsEnabled);

            void Escape(bool repeat)
            {
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = window };
                InputManager.Current.ProcessInput(key);
                Assert.Equal(repeat, key.IsRepeat);
                Assert.True(key.Handled);
                Assert.True(window.IsVisible);
            }
        }
        finally { window.Close(); }
    });

    private static void Wait(Task task)
    {
        StaThread.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }
}
