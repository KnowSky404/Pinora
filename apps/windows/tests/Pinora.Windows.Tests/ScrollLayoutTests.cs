using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ScrollLayoutTests
{
    private static ScrollReview Review(int frames) =>
        new(new Whiteboard(40, 64, false).Create(), frames, "Paused", true, undoCount: frames - 1);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task FirstFrameAloneCannotBeKept() => StaThread.Run(() =>
    {
        var review = Review(1);
        try { Assert.False(review.FinishOnly()); }
        finally { review.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", 2)]
    [InlineData("en-US", 2)]
    [InlineData("zh-CN", 3)]
    [InlineData("en-US", 3)]
    public Task LayoutChangeStopsCaptureButKeepsTrimAndSafeUndo(string locale, int frames) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var review = Review(frames);
        var panel = (DockPanel)review.Content;
        var controls = panel.Children.OfType<WrapPanel>().First();
        var mode = controls.Children.OfType<ComboBox>().Single();
        var buttons = controls.Children.OfType<Button>().ToArray();
        var capture = buttons.Single(b => Equals(b.Content, Ui.CaptureS));
        var edit = buttons.Single(b => Equals(b.Content, Ui.ReviewInEditor));
        var undo = buttons.Single(b => b != capture && b != edit && !b.IsCancel);
        var trim = panel.Children.OfType<WrapPanel>().Where(p => p.Visibility == Visibility.Visible)
            .SelectMany(p => p.Children.OfType<TextBox>()).ToArray();
        trim[0].Text = "3";
        trim[1].Text = "7";
        mode.SelectedIndex = 1;
        Assert.True(review.Speed.IsEnabled);
        if (frames == 3) Assert.True(review.FinishOnly());

        var check = review.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                Assert.True(review.FinishOnly());
                string guidance = string.Join(" ", panel.Children.OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));
                Assert.Contains(Ui.Chinese ? "显示" : "display", guidance, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Ui.UseTheCaptureShortcutToPause, guidance);
                Assert.False(capture.IsEnabled);
                Assert.False(mode.IsEnabled);
                Assert.False(review.Speed.IsEnabled);
                Assert.True(edit.IsVisible && edit.IsEnabled);
                Assert.All(trim, input => Assert.True(input.IsVisible && input.IsEnabled));
                Assert.Equal(frames > 2, undo.IsVisible && undo.IsEnabled);
                Click(capture);
                Assert.True(review.IsVisible);
                Assert.False(review.Resume);
                if (frames == 2)
                {
                    Click(undo);
                    Assert.True(review.IsVisible);
                    Click(edit);
                }
                else Click(undo);
            }
            finally { if (review.IsVisible) review.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        review.ShowDialog();
        Assert.True(check.Task.IsCompletedSuccessfully, check.Task.Exception?.ToString());
        Assert.Equal(frames > 2, review.Undo);
        if (frames == 2) Assert.Equal(new Int32Rect(0, 3, 40, 54), review.Crop);
    });

    [Fact]
    public Task RepeatedLayoutChangesDoNotRestartTheIdleGracePeriod() => StaThread.Run(() =>
    {
        var review = Review(2);
        try
        {
            review.Show();
            review.IdleElapsed();
            Assert.True(review.ContinueReview.IsVisible);
            Assert.True(review.FinishOnly());
            Assert.True(review.FinishOnly());
            Assert.True(review.ContinueReview.IsVisible);
            review.IdleElapsed();
            Assert.False(review.IsVisible);
            Assert.False(review.Resume);
            Assert.Null(review.Crop);
        }
        finally { if (review.IsVisible) review.Close(); }
    });
}
