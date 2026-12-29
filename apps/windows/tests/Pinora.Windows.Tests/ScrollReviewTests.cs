using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class ScrollReviewTests
{
    [Fact]
    public async Task UnverifiedAndCancelledTargetsNeverEnterTheFirstReview()
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        PixelRect area = new(work.X + 40, work.Y + 40, 64, 48);
        var first = new CapturedFrame(area, new byte[CapturedFrame.ByteCount(area)]);
        var closed = new ScrollTarget(-1, (uint)Environment.ProcessId + 1, area);
        var capture = new ScrollCapture(_ => Assert.Fail("An unverified target reached the review."));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => capture.Run(first, closed, default));
        Assert.Equal(Ui.ScrollNeedsSameWindow, error.Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => capture.Run(first, closed, new(true)));
    }

    [Fact]
    public Task LayeredAndClickThroughPinsCannotServeAsScrollSurfaces() => StaThread.Run(() =>
    {
        var window = new Window { AllowsTransparency = true, WindowStyle = WindowStyle.None,
            Background = System.Windows.Media.Brushes.Transparent, Width = 200, Height = 120 };
        try
        {
            window.Show();
            nint handle = new WindowInteropHelper(window).Handle;
            Assert.False(ScrollTarget.CaptureStack().Single(t => t.Window == handle).SupportsScroll);
            PinDesktop.PassClicks(handle, true);
            Assert.False(ScrollTarget.CaptureStack().Single(t => t.Window == handle).SupportsScroll);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void BusyShortcutPausesWithoutStartingAnotherCapture()
    {
        int starts = 0, pauses = 0;
        Pinora.App.PinoraApplication.RouteCapture(null, null, true, () => starts++, false, () => pauses++);
        Pinora.App.PinoraApplication.RouteCapture(null, null, true, () => starts++, true, () => pauses++);
        Assert.Equal(1, pauses);
        Assert.Equal(0, starts);
    }

    [Fact]
    public Task EditingResetsTheIdleWarningAndOnlyTwoIdleIntervalsDiscard() => StaThread.Run(() =>
    {
        var review = new ScrollReview(new Whiteboard(40, 64, false).Create(), 2, "Paused", true);
        review.Show();
        review.IdleElapsed();
        Assert.True(review.ContinueReview.IsVisible);
        var panel = (System.Windows.Controls.DockPanel)review.Content;
        panel.Children.OfType<System.Windows.Controls.WrapPanel>()
            .SelectMany(p => p.Children.OfType<System.Windows.Controls.TextBox>()).First().Text = "1";
        Assert.False(review.ContinueReview.IsVisible);
        review.IdleElapsed();
        Assert.True(review.IsVisible);
        review.IdleElapsed();
        Assert.False(review.IsVisible);
        Assert.Null(review.Crop);
    });

    [Fact]
    public void ProgressStaysOutsideTheSelectionOrFallsBackToReview()
    {
        PixelRect work = new(-1200, -80, 1200, 800);
        Assert.Null(ScrollProgress.Position(work, work, 160, 286));
        PixelRect area = new(-1100, 0, 740, 600);
        var box = Assert.IsType<PixelRect>(ScrollProgress.Position(area, work, 240, 429));
        Assert.Equal(box, work.Intersect(box));
        Assert.True(area.Intersect(box).IsEmpty);
    }

    private static CapturedFrame View(int start, int height = 64)
    {
        PixelRect area = new(0, 0, 1, height);
        var pixels = new byte[CapturedFrame.ByteCount(area)];
        for (int y = 0; y < area.Height; y++)
            BitConverter.TryWriteBytes(pixels.AsSpan(y * 4), start + y);
        return new(area, pixels);
    }

    private static Button[] Actions(ScrollReview review) =>
        ((DockPanel)review.Content).Children.OfType<WrapPanel>().First().Children.OfType<Button>().ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public Task AFullImageCanStillBeEditedOrUndoneWithASegmentLeft(int remaining) => StaThread.Run(() =>
    {
        var stitcher = new ScrollStitcher(View(0, 16383), default);
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(1, 16383), default, 1));
        var bitmap = FrameBitmap.Create(stitcher.Compose(default));
        var capture = new ScrollCapture(_ => { });
        var review = capture.Review(stitcher, bitmap, "", remaining, 1);
        var actions = Actions(review);
        Assert.False(actions[0].IsEnabled);
        string guidance = string.Join(" ", ((DockPanel)review.Content).Children.OfType<TextBlock>().Select(t => t.Text));
        Assert.DoesNotContain(Ui.UseTheCaptureShortcutToPause, guidance);
        Assert.DoesNotContain(Ui.Chinese ? "再小幅" : "then scroll", guidance);
        Assert.Contains("16383", guidance);
        Assert.Equal(remaining > 0 ? Visibility.Visible : Visibility.Collapsed, actions[1].Visibility);
        Assert.True(actions[2].IsEnabled);
        review.Loaded += (_, _) => review.Dispatcher.InvokeAsync(() =>
        {
            actions[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            actions[remaining > 0 ? 1 : 2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        review.ShowDialog();
        Assert.False(review.Resume);
        if (remaining == 0)
        {
            Assert.Equal(new Int32Rect(0, 0, 1, 16384), review.Crop);
            return;
        }
        Assert.True(review.Undo && stitcher.Undo());
        var retry = capture.Review(stitcher, FrameBitmap.Create(stitcher.Compose(default)), "", remaining, 1);
        Assert.True(Actions(retry)[0].IsEnabled);
        Assert.False(Actions(retry)[2].IsEnabled);
        Actions(retry)[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Null(retry.Crop);
        retry.Close();
    });

    [Fact]
    public Task LastSegmentUndoKeepsTwoFramesWithoutOfferingResume() => StaThread.Run(() =>
    {
        var capture = new ScrollCapture(_ => { });
        var stitcher = new ScrollStitcher(View(0), default);
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(8), default));
        Assert.Equal(ScrollStep.Added, stitcher.Append(View(16), default));
        foreach (int count in new[] { 3, 2 })
        {
            var preview = FrameBitmap.Create(stitcher.Compose(default));
            string message = count == 3 ? Ui.CaptureLimitReachedCheckTheAccepted : Ui.ScrollUndo(false);
            var review = capture.Review(stitcher, preview, message, 0, 1);
            var panel = (DockPanel)review.Content;
            var buttons = Actions(review);
            string text = string.Join(" ", panel.Children.OfType<TextBlock>().Select(t => t.Text));
            Assert.DoesNotContain(Ui.Chinese ? "继续" : "continuing", text);
            Assert.False(buttons[0].IsEnabled);
            Assert.Equal(count > 2, buttons[1].Visibility == Visibility.Visible);
            review.Loaded += (_, _) => review.Dispatcher.InvokeAsync(() =>
            {
                buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (review.IsVisible) buttons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            review.ShowDialog();
            Assert.Equal(count > 2, review.Undo);
            if (review.Undo) Assert.True(stitcher.Undo());
            else Assert.Equal(new Int32Rect(0, 0, 1, 72), review.Crop);
        }
    });

    [Fact]
    public Task ProgressWindowAndAutomaticModeRespectBoundsAndDirection() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, 40, 64);
        var bitmap = new Whiteboard(40, 64, false).Create();
        using var progress = ScrollProgress.Open(area, () => { });
        Assert.NotNull(progress);
        progress.Update(bitmap, 2, 64);
        Assert.True(PinDesktop.Bounds(new WindowInteropHelper(progress).Handle)!.Value.Intersect(area).IsEmpty);
        var review = new ScrollReview(bitmap, 2, "Paused", true, direction: -1, undoCount: 1);
        var panel = (System.Windows.Controls.DockPanel)review.Content;
        var actions = panel.Children.OfType<System.Windows.Controls.WrapPanel>().First();
        var mode = actions.Children.OfType<System.Windows.Controls.ComboBox>().Single();
        Assert.Equal(0, mode.SelectedIndex);
        Assert.Equal(2, mode.Items.Count);
        Assert.False(review.Speed.IsEnabled);
        Assert.Equal(320, review.WheelDelay);
        mode.SelectedIndex = 1;
        Assert.True(review.Speed.IsEnabled);
        review.Speed.SelectedIndex = 0;
        Assert.Equal(640, review.WheelDelay);
        review.Speed.SelectedIndex = 2;
        Assert.Equal(200, review.WheelDelay);
        review.Loaded += (_, _) => review.Dispatcher.InvokeAsync(() =>
            actions.Children.OfType<System.Windows.Controls.Button>().First().RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)));
        review.ShowDialog();
        Assert.True(review.Resume);
        Assert.Equal(-1, review.AutoDirection);
        Assert.Throws<OperationCanceledException>(() => default(ScrollTarget).Wheel(area, default, 1, new(true)));
    });

    [Fact]
    public Task ReviewTrimBoundsAndTrayCancelReleaseTheDialog() => StaThread.Run(() =>
    {
        var bitmap = new Whiteboard(40, 64, false).Create();
        Assert.Equal(new Int32Rect(0, 15, 40, 1), ScrollReview.TryTrim(bitmap, "15", "48"));
        Assert.Null(ScrollReview.TryTrim(bitmap, "16", "48"));
        Assert.Null(ScrollReview.TryTrim(bitmap, "-1", "3"));
        Assert.Null(ScrollReview.TryTrim(bitmap, "a", "3"));
        var controller = new CaptureController(new PinWindows(), (_, error) => throw error);
        var review = new ScrollReview(bitmap, 2, "Paused", true);
        review.Loaded += (_, _) => review.Dispatcher.InvokeAsync(controller.Cancel);
        controller.ShowDialog(review);
        Assert.False(review.Resume);
        Assert.Null(review.Crop);
        Assert.Equal(nint.Zero, new WindowInteropHelper(review).Handle);
    });

    [Fact]
    public Task RejectsPinoraOverlaysAndCancelledPixelReads() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X + 32, work.Y + 32, 180, 140);
        var frame = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)]);
        _ = session.Interact(Stopwatch.GetTimestamp());
        // The overlay becomes hit-testable when the first frozen frame is ready.
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        NativeDesktop.WaitForComposition();
        Assert.Throws<InvalidOperationException>(() => ScrollTarget.Find(new(bounds.X + 40, bounds.Y + 40, 80, 40)));
        Assert.Throws<OperationCanceledException>(() => DesktopCapture.Sample(default, bounds, new(true)));
    });
}
