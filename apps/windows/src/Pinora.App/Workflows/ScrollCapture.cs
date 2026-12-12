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
    private bool pause;

    public void Pause() => pause = true;

    public async Task<BitmapSource?> Run(CapturedFrame first, CancellationToken token)
    {
        var area = first.Bounds;
        var (target, stitcher) = await Task.Run(() =>
        {
            NativeDesktop.WaitForComposition();
            var window = ScrollTarget.Find(area);
            return (window, new ScrollStitcher(first, token));
        }, token);

        string message = "Set fixed bars in pixels. Exclude scroll bars and moving overlays.";
        int remaining = 15;
        bool stopped = false;
        while (true)
        {
            var preview = await Task.Run(() => FrameBitmap.Create(stitcher.Compose(token)), token);
            token.ThrowIfCancellationRequested();
            var review = new ScrollReview(preview, stitcher.Count, message, remaining > 0, remaining == 15);
            showDialog(review);
            token.ThrowIfCancellationRequested();
            if (!review.Resume)
            {
                if (review.Crop is not { } crop)
                    return null;
                return await Task.Run(() =>
                {
                    // Detach the trimmed output so a pin or recent item cannot retain discarded rows.
                    var result = new WriteableBitmap(new CroppedBitmap(preview, crop));
                    result.Freeze();
                    return (BitmapSource)result;
                }, token);
            }

            if (remaining == 15 && (review.FixedTop != 0 || review.FixedBottom != 0 || review.Tolerant))
                stitcher = await Task.Run(() => new ScrollStitcher(first, token, review.FixedTop,
                    review.FixedBottom, review.Tolerant), token);
            pause = false;
            remaining--;
            message = "Paused. Inspect the join before continuing.";
            await Task.Run(NativeDesktop.WaitForComposition, token);
            var period = Stopwatch.StartNew();
            while (!pause && period.Elapsed < TimeSpan.FromSeconds(8))
            {
                ScrollStep step;
                try
                {
                    step = await Task.Run(() =>
                    {
                        var frame = DesktopCapture.Sample(target, area, token);
                        return stitcher.Append(frame, token);
                    }, token);
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    CaptureMetrics.Log.OperationFailed(error.HResult);
                    message = "Target unavailable or covered. Sampling stopped. Check the accepted frames.";
                    stopped = true;
                    remaining = 0;
                    break;
                }
                if (step == ScrollStep.Limit)
                {
                    remaining = 0;
                    break;
                }
                if (step == ScrollStep.Unmatched)
                {
                    message = "No unique overlap. Return to the last matching area and scroll less.";
                    break;
                }
                await Task.Delay(160, token);
            }
            if (!stopped && remaining == 0)
                message = "Capture limit reached. Check the accepted frames.";
        }
    }
}
