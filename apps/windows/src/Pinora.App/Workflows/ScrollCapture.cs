using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal sealed class ScrollCapture(Action<Window> showDialog)
{
    private const int MaxSegments = 15;
    private volatile bool pause;

    public void Pause() => pause = true;

    internal bool LayoutInvalidated { get; private set; }

    internal bool PreserveReview(ScrollReview? review)
    {
        if (review is { IsVisible: true } && review.FinishOnly())
            LayoutInvalidated = true;
        // A second notification can arrive while an undo or crop is running.
        return LayoutInvalidated;
    }

    internal ScrollReview Review(ScrollStitcher stitcher, BitmapSource preview, string message, int remaining, int speed)
    {
        if (LayoutInvalidated) remaining = 0;
        // With no segments left, preserve a join for export. Otherwise undo can restore capacity.
        int undo = remaining > 0 ? stitcher.UndoCount : Math.Min(stitcher.UndoCount, Math.Max(0, stitcher.Count - 2));
        bool setup = remaining == MaxSegments;
        bool allowed = remaining > 0 && stitcher.CanAppend;
        var review = new ScrollReview(preview, stitcher.Count, setup ? message : message + "\n" + Guide(stitcher, allowed),
            allowed, setup, stitcher.Direction, undo, speed);
        if (LayoutInvalidated) review.FinishOnly();
        return review;
    }

    private static string Guide(ScrollStitcher capture, bool allowed)
    {
        string bars = Ui.Chinese
            ? $"固定栏 上 {capture.FixedTop} / 下 {capture.FixedBottom} px · {(capture.Tolerant ? "允许小幅变化" : "精确匹配")}"
            : $"Fixed top {capture.FixedTop} / bottom {capture.FixedBottom} px · {(capture.Tolerant ? "Small changes allowed" : "Exact match")}";
        if (capture.LastJoinRow is not int row) return bars;
        string join = bars + (Ui.Chinese ? $"\n最近接缝在第 {row} 行后。" : $"\nLast join after row {row}.");
        if (!allowed) return join;
        return join + (Ui.Chinese
            ? $"对齐预览{(capture.Direction > 0 ? "底部" : "顶部")}内容，再小幅向{(capture.Direction > 0 ? "下" : "上")}滚动。"
            : $" Match the {(capture.Direction > 0 ? "bottom" : "top")} of the preview, then scroll {(capture.Direction > 0 ? "down" : "up")} a little.");
    }

    public async Task<BitmapSource?> Run(CapturedFrame first, ScrollTarget target, CancellationToken token)
    {
        var area = first.Bounds;
        var stitcher = await Task.Run(() =>
        {
            NativeDesktop.WaitForComposition();
            token.ThrowIfCancellationRequested();
            try { target.Verify(area); }
            catch (InvalidOperationException error)
            {
                throw new InvalidOperationException(Ui.ScrollNeedsSameWindow, error);
            }
            return new ScrollStitcher(first, token);
        }, token);

        string message = Ui.SetFixedBarsInPixelsExclude;
        int remaining = MaxSegments, speed = 1;
        PixelPoint center = new(area.X + area.Width / 2, area.Y + area.Height / 2);
        while (true)
        {
            var preview = await Task.Run(() => FrameBitmap.Create(stitcher.Count == 1 ? first : stitcher.Compose(token)), token);
            token.ThrowIfCancellationRequested();
            var review = Review(stitcher, preview, message, remaining, speed);
            showDialog(review);
            speed = review.Speed.SelectedIndex;
            token.ThrowIfCancellationRequested();
            // A layout notification may race a click while the modal window is closing.
            if (LayoutInvalidated && (review.Resume || review.Undo && stitcher.Count <= 2))
                continue;
            if (review.Undo && stitcher.Undo())
            {
                message = Ui.ScrollUndo(remaining > 0);
                continue;
            }
            if (!review.Resume)
            {
                if (review.Crop is not { } crop)
                    return null;
                if (crop.Width == preview.PixelWidth && crop.Height == preview.PixelHeight) return preview;
                return await Task.Run(() =>
                {
                    // Detach the trimmed output so a pin or recent item cannot retain discarded rows.
                    var result = new WriteableBitmap(new CroppedBitmap(preview, crop));
                    result.Freeze();
                    return (BitmapSource)result;
                }, token);
            }

            // Retain shortcuts received while the stitcher is being prepared.
            pause = false;
            if (remaining == MaxSegments && (review.FixedTop != 0 || review.FixedBottom != 0 || review.Tolerant))
                stitcher = await Task.Run(() => new ScrollStitcher(first, token, review.FixedTop,
                    review.FixedBottom, review.Tolerant), token);
            if (remaining == MaxSegments)
                center = center with { Y = area.Y + review.FixedTop +
                    (area.Height - review.FixedTop - review.FixedBottom) / 2 };
            remaining--;
            message = Ui.PausedInspectTheJoinBeforeContinuing;
            using var progress = ScrollProgress.Open(area, Pause);
            async Task Refresh()
            {
                if (progress != null)
                {
                    var thumbnail = await Task.Run(() => FrameBitmap.Create(stitcher.Thumbnail(token)), token);
                    progress.Update(thumbnail, stitcher.Count, stitcher.Height);
                }
            }
            await Refresh();
            await Task.Run(NativeDesktop.WaitForComposition, token);
            var pacer = new ScrollPacer();
            int auto = review.AutoDirection;
            int wheelDelay = review.WheelDelay;
            var period = Stopwatch.StartNew();
            while (!pause && period.Elapsed < TimeSpan.FromSeconds(8))
            {
                ScrollStep step;
                try
                {
                    step = await Task.Run(() =>
                    {
                        var frame = DesktopCapture.Sample(target, area, token);
                        return stitcher.Append(frame, token, auto);
                    }, token);
                    if (!stitcher.CanAppend || step == ScrollStep.Limit)
                    {
                        message = stitcher.CanAppend ? Ui.ScrollStepTooLarge : Ui.CaptureLimitReachedCheckTheAccepted;
                        break;
                    }
                    if (step == ScrollStep.Added)
                        await Refresh();
                    if (auto != 0 && !pause && step is ScrollStep.Added or ScrollStep.Unchanged)
                    {
                        if (stitcher.Direction != 0 && stitcher.Direction != auto)
                            break;
                        var decision = pacer.Observe(step);
                        if (decision == ScrollDecision.Wait)
                        {
                            await Task.Delay(160, token);
                            continue;
                        }
                        if (decision == ScrollDecision.Pause)
                        {
                            message = Ui.Chinese ? "画面未变化，可能已到边界。可切换手动滚动。" :
                                "No change. The page may have ended. Try manual scrolling.";
                            break;
                        }
                        if (period.ElapsedMilliseconds >= 8000 - wheelDelay - 280)
                            break;
                        if (!await Task.Run(() => !pause && target.Wheel(area, center, auto, token), token))
                        {
                            if (!pause)
                                message = Ui.Chinese ? "自动滚动不可用，请改用手动滚动。" :
                                    "Automatic scrolling unavailable. Try manual scrolling.";
                            break;
                        }
                        await Task.Delay(wheelDelay, token);
                        continue;
                    }
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    CaptureMetrics.Log.OperationFailed(error.HResult);
                    message = Ui.TargetUnavailableOrCoveredSamplingStopped;
                    break;
                }
                if (step == ScrollStep.Unmatched)
                {
                    message = auto == 0 ? Ui.NoUniqueOverlapReturnToThe : Ui.NoMatchingScrollDirection;
                    break;
                }
                await Task.Delay(160, token);
            }
            if (remaining == 0)
                message = Ui.CaptureLimitReachedCheckTheAccepted;
        }
    }
}
