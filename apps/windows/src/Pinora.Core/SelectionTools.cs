namespace Pinora.Core;

public static class SelectionTools
{
    public static IEnumerable<PixelPoint> Grips(PixelRect box)
    {
        if (box.IsEmpty)
            yield break;
        int cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        if (box.Width >= 3 && box.Height >= 3)
        {
            yield return new(box.X, box.Y);
            yield return new(box.Right - 1, box.Y);
            yield return new(box.X, box.Bottom - 1);
            yield return new(box.Right - 1, box.Bottom - 1);
        }
        if (box.Width >= 3 && box.Height >= 24)
        {
            yield return new(box.X, cy);
            yield return new(box.Right - 1, cy);
        }
        if (box.Height >= 3 && box.Width >= 24)
        {
            yield return new(cx, box.Y);
            yield return new(cx, box.Bottom - 1);
        }
    }

    // A drag across gaps can exceed the pixel limit. Permit only smaller intermediate steps.
    public static bool Fits(PixelRect region, PixelRect desktop, IEnumerable<PixelRect> displays,
        long previousArea = 0) =>
        !region.IsEmpty && (region.Area <= CapturedFrame.MaxPixels || region.Area < previousArea) &&
        region.X >= desktop.X && region.Y >= desktop.Y &&
        (long)region.X + region.Width <= desktop.Right && (long)region.Y + region.Height <= desktop.Bottom &&
        displays.Any(display => !display.Intersect(region).IsEmpty);

    // dx/dy identify a physical edge. Shift moves ten pixels or reverses a one-pixel resize.
    public static PixelRect Adjust(PixelRect box, PixelRect desktop, int dx, int dy, bool resize, bool shift)
    {
        if (box.IsEmpty || (dx, dy) is not ((-1, 0) or (1, 0) or (0, -1) or (0, 1)))
            return box;
        if (!resize)
        {
            int step = shift ? 10 : 1;
            return box with
            {
                X = (int)Math.Clamp((long)box.X + dx * step, desktop.X, desktop.Right - box.Width),
                Y = (int)Math.Clamp((long)box.Y + dy * step, desktop.Y, desktop.Bottom - box.Height)
            };
        }
        if (shift && (dx != 0 ? box.Width : box.Height) == 1)
            return box;
        if (!shift && (dx < 0 && box.X == desktop.X || dx > 0 && box.Right == desktop.Right ||
                       dy < 0 && box.Y == desktop.Y || dy > 0 && box.Bottom == desktop.Bottom))
            return box;

        int stepSize = shift ? -1 : 1;
        return new PixelRect(box.X - (dx < 0 ? stepSize : 0), box.Y - (dy < 0 ? stepSize : 0),
            box.Width + (dx != 0 ? stepSize : 0), box.Height + (dy != 0 ? stepSize : 0));
    }

    public static PixelRect? FitAspect(PixelRect box, int width, int height)
    {
        if (width <= 0 || height <= 0 || box.IsEmpty)
            return null;
        int factor = Math.Min(box.Width / width, box.Height / height);
        if (factor == 0)
            return null;
        return box with { Width = factor * width, Height = factor * height };
    }
}

public sealed class RegionHistory
{
    private PixelRect[] layout = [];
    private readonly List<PixelRect> regions = [];

    public IReadOnlyList<PixelRect> ForLayout(IEnumerable<PixelRect> displays)
    {
        var next = displays.OrderBy(r => r.X).ThenBy(r => r.Y).ThenBy(r => r.Width).ThenBy(r => r.Height).ToArray();
        if (!next.SequenceEqual(layout))
        {
            regions.Clear();
            layout = next;
        }
        return regions.ToArray();
    }

    public void Remember(PixelRect region)
    {
        regions.Remove(region);
        regions.Insert(0, region);
        if (regions.Count > 12)
            regions.RemoveAt(12);
    }
}
