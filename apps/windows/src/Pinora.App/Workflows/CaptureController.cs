using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal sealed class CaptureController(PinWindows pins, Action<string, Exception> reportError)
{
    private CancellationTokenSource? current;
    private SelectionSession? session;
    private bool stopping;

    public async void Start()
    {
        if (current != null || stopping)
            return;

        long requestedAt = Stopwatch.GetTimestamp();
        using CancellationTokenSource cancellation = new();
        current = cancellation;
        try
        {
            var result = await Select(requestedAt, cancellation.Token);
            if (result != null && !cancellation.IsCancellationRequested)
                await Output(result.Value);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Display changes and application exit cancel the active capture.
        }
        catch (Exception error) when (error is Win32Exception or ExternalException or IOException
                                      or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            if (!stopping)
            {
                string message = error is InvalidOperationException or ArgumentOutOfRangeException
                    ? error.Message : "Pinora could not complete this capture. Try again from the tray.";
                reportError(message, error);
            }
        }
        finally
        {
            current = null;
        }
    }

    public void Cancel()
    {
        current?.Cancel();
        session?.Cancel();
    }

    public void Stop()
    {
        stopping = true;
        Cancel();
    }

    private async Task<(Selection Selection, BitmapSource Bitmap)?> Select(long requestedAt, CancellationToken cancellation)
    {
        Window[] hidden = pins.HideForCapture();
        try
        {
            var (frames, images) = await Task.Run(() => PrepareDesktop(cancellation), cancellation);
            cancellation.ThrowIfCancellationRequested();

            Selection? selected;
            using (var active = new SelectionSession(frames, images))
            {
                session = active;
                selected = await active.Interact(requestedAt);
            }
            session = null;
            if (selected == null)
                return null;

            var selection = selected.Value;
            BitmapSource cropped = await Task.Run(() => FrameBitmap.Create(FrameCrop.Compose(frames, selection.Bounds)),
                cancellation);
            return (selection, cropped);
        }
        finally
        {
            session = null;
            if (!stopping)
                pins.RestoreAfterCapture(hidden);
        }
    }

    private static (CapturedFrame[] Frames, BitmapSource[] Images) PrepareDesktop(CancellationToken cancellation)
    {
        MonitorInfo[] monitors = NativeDesktop.EnumerateMonitors();
        long started = Stopwatch.GetTimestamp();
        NativeDesktop.WaitForComposition();
        CapturedFrame[] frames = DesktopCapture.Freeze(monitors, cancellation);
        CaptureMetrics.Log.DesktopFrozen(CaptureMetrics.Elapsed(started), frames.Length);

        var images = new BitmapSource[frames.Length];
        for (int index = 0; index < frames.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            images[index] = FrameBitmap.Create(frames[index]);
        }

        return (frames, images);
    }

    private async Task Output((Selection Selection, BitmapSource Bitmap) result)
    {
        long started;
        switch (result.Selection.Action)
        {
            case CaptureAction.Copy:
                started = Stopwatch.GetTimestamp();
                await CaptureOutput.Copy(result.Bitmap);
                CaptureMetrics.Log.CopyCompleted(CaptureMetrics.Elapsed(started));
                break;
            case CaptureAction.Save:
                var dialog = new SaveFileDialog
                {
                    Title = "Save Pinora capture",
                    Filter = "PNG image (*.png)|*.png",
                    DefaultExt = ".png",
                    AddExtension = true,
                    OverwritePrompt = true,
                    FileName = $"Pinora-{DateTime.Now:yyyyMMdd-HHmmss}.png"
                };
                if (dialog.ShowDialog() == true)
                {
                    started = Stopwatch.GetTimestamp();
                    await Task.Run(() => CaptureOutput.Save(result.Bitmap, dialog.FileName));
                    CaptureMetrics.Log.SaveCompleted(CaptureMetrics.Elapsed(started));
                }
                break;
            case CaptureAction.Pin:
                started = Stopwatch.GetTimestamp();
                pins.Add(result.Bitmap, result.Selection.Endpoint);
                CaptureMetrics.Log.PinCreated(CaptureMetrics.Elapsed(started));
                break;
        }
    }
}
