using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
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
        NativeDesktop.WaitForComposition();
        Assert.Throws<InvalidOperationException>(() => ScrollTarget.Find(new(bounds.X + 40, bounds.Y + 40, 80, 40)));
        Assert.Throws<OperationCanceledException>(() => DesktopCapture.Sample(default, bounds, new(true)));
    });
}
