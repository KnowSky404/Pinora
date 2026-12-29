using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal static class WindowSnap
{
    public static ScrollTarget At(ScrollTarget[] targets, PixelPoint point)
    {
        // The frozen snapshot is already in front-to-back order.
        foreach (var target in targets)
            if (target.Bounds.Contains(point))
                return target;
        return default;
    }

    public static PixelRect Preview(ScrollTarget[] targets, PixelPoint point, PixelRect desktop)
    {
        var box = At(targets, point).Bounds.Intersect(desktop);
        return box.Area <= CapturedFrame.MaxPixels ? box : default;
    }

    // A provider can hang even after the caller times out. Never queue more work behind it.
    private static int busy;

    public static async Task<PixelRect> Resolve(ScrollTarget target, PixelPoint cursor,
        Func<ScrollTarget, PixelPoint, PixelRect>? probe = null, int timeout = 400)
    {
        // Settings is a whole-window target only. Do not probe our own UI Automation tree.
        if (target.Process == Environment.ProcessId || Interlocked.Exchange(ref busy, 1) != 0)
            return target.Bounds;
        try
        {
            return await Task.Run(() =>
            {
                try { return (probe ?? Probe)(target, cursor); }
                catch (Exception) { return target.Bounds; }
                finally { Volatile.Write(ref busy, 0); }
            }).WaitAsync(TimeSpan.FromMilliseconds(timeout));
        }
        catch (TimeoutException) { return target.Bounds; }
    }

    private static PixelRect Probe(ScrollTarget target, PixelPoint point)
    {
        // FromPoint would hit the topmost capture overlay. Start at the underlying HWND.
        var node = AutomationElement.FromHandle(target.Window);
        var walker = TreeWalker.ControlViewWalker;
        var result = target.Bounds;
        int remaining = 128;
        for (int depth = 0; depth < 12 && remaining > 0; depth++)
        {
            var child = walker.GetFirstChild(node);
            while (child != null && remaining-- > 0)
            {
                var box = child.Current.BoundingRectangle;
                if (box.Contains(point.X, point.Y) && !child.Current.IsOffscreen)
                {
                    var clipped = PixelRect.FromEdges(checked((int)Math.Floor(box.Left)), checked((int)Math.Floor(box.Top)),
                        checked((int)Math.Ceiling(box.Right)), checked((int)Math.Ceiling(box.Bottom))).Intersect(result);
                    if (clipped.Contains(point))
                    {
                        result = clipped;
                        break;
                    }
                }
                child = walker.GetNextSibling(child);
            }
            if (child == null)
                break;
            node = child;
        }
        return target.Unchanged() ? result : target.Bounds;
    }
}
