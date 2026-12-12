using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal readonly record struct Selection(PixelRect Bounds, PixelPoint Endpoint, CaptureAction Action);

internal sealed class SelectionSession : IDisposable
{
    private readonly OverlayWindow[] windows;
    private readonly PixelRect desktop;
    private readonly TaskCompletionSource<Selection?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private OverlayWindow? pointerOwner;
    private RegionDrag drag;
    private PixelPoint previousEndpoint;
    private PixelPoint endpoint;
    private PixelRect selection;
    private bool confirmedRegion;
    private bool disposed;
    private long shownAt;

    public SelectionSession(CapturedFrame[] frames, BitmapSource[] images)
    {
        desktop = PixelRect.Enclose(frames.Select(frame => frame.Bounds));
        windows = frames.Select((frame, index) => new OverlayWindow(frame.Bounds, images[index])).ToArray();
        foreach (OverlayWindow window in windows)
        {
            window.PointerPressed += Press;
            window.PointerMoved += Update;
            window.PointerReleased += Release;
            window.PointerLost += CancelDrag;
            window.Cancelled += Cancel;
            window.Confirmed += Confirm;
            window.Closed += (_, _) => Cancel();
            window.ContentRendered += (_, _) =>
            {
                if (shownAt == 0 && !disposed)
                    shownAt = System.Diagnostics.Stopwatch.GetTimestamp();
            };
        }
    }

    public Task<Selection?> Interact(long requestedAt)
    {
        int rendered = 0;
        foreach (OverlayWindow window in windows)
        {
            window.ContentRendered += (_, _) =>
            {
                if (++rendered == windows.Length && !disposed)
                    CaptureMetrics.Log.OverlayReady(CaptureMetrics.Elapsed(requestedAt));
            };
            window.ShowOnDisplay();
        }

        PixelPoint cursor = NativeDesktop.CursorPosition();
        (windows.FirstOrDefault(window => window.Display.Contains(cursor)) ?? windows[0]).Activate();
        return completion.Task;
    }

    public void Cancel() => completion.TrySetResult(null);

    private void Press(OverlayWindow window)
    {
        if (pointerOwner != null || completion.Task.IsCompleted)
            return;

        try
        {
            PixelPoint origin = Constrain(NativeDesktop.CursorPosition());
            if (!window.CaptureMouse())
                return;

            drag = new RegionDrag(selection, origin, desktop, window.GripPixels);
            previousEndpoint = endpoint;
            confirmedRegion = false;
            foreach (OverlayWindow overlay in windows)
                overlay.HideActions();

            pointerOwner = window;
            Update();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private void Update()
    {
        if (pointerOwner == null || completion.Task.IsCompleted)
            return;

        try
        {
            endpoint = Constrain(NativeDesktop.CursorPosition());
            selection = drag.At(endpoint);
            foreach (OverlayWindow window in windows)
                window.RenderSelection(selection);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private PixelPoint Constrain(PixelPoint point) => new(
        Math.Clamp(point.X, desktop.X, desktop.Right - 1),
        Math.Clamp(point.Y, desktop.Y, desktop.Bottom - 1));

    private void Release()
    {
        if (pointerOwner == null)
            return;

        Update();
        OverlayWindow start = pointerOwner;
        pointerOwner = null;
        start.ReleaseMouseCapture();
        if (completion.Task.IsCompleted)
            return;

        if (!windows.Any(window => !window.Display.Intersect(selection).IsEmpty))
        {
            RestoreSelection();
            return;
        }

        ShowActions();
        if (shownAt != 0)
            CaptureMetrics.Log.SelectionReady(CaptureMetrics.Elapsed(shownAt));
    }

    private void CancelDrag()
    {
        if (pointerOwner == null)
            return;

        pointerOwner = null;
        RestoreSelection();
    }

    private void RestoreSelection()
    {
        selection = drag.Original;
        endpoint = previousEndpoint;
        foreach (OverlayWindow window in windows)
            window.RenderSelection(selection);
        if (!selection.IsEmpty)
            ShowActions();
    }

    private void ShowActions()
    {
        confirmedRegion = true;
        var target = windows.FirstOrDefault(window => window.Display.Contains(endpoint) && selection.Contains(endpoint))
            ?? windows.First(window => !window.Display.Intersect(selection).IsEmpty);
        target.ShowActions(selection);
    }

    private void Confirm(CaptureAction action)
    {
        if (confirmedRegion)
            completion.TrySetResult(new Selection(selection, endpoint, action));
    }

    public void Dispose()
    {
        disposed = true;
        pointerOwner = null;
        Cancel();
        foreach (OverlayWindow window in windows.Where(window => new System.Windows.Interop.WindowInteropHelper(window).Handle != 0))
            window.Close();
    }
}
