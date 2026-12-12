namespace Pinora.Core;

public static class SelectionTools
{
    public static bool Fits(PixelRect region, PixelRect desktop, IEnumerable<PixelRect> displays) =>
        region.Area is > 0 and <= CapturedFrame.MaxPixels &&
        region.X >= desktop.X && region.Y >= desktop.Y &&
        (long)region.X + region.Width <= desktop.Right && (long)region.Y + region.Height <= desktop.Bottom &&
        displays.Any(display => !display.Intersect(region).IsEmpty);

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
