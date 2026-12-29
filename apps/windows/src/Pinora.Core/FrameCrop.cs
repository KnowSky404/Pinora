namespace Pinora.Core;

public static class FrameCrop
{
    // The last intersecting display wins where monitors overlap.
    public static int LastVisibleIndex(IReadOnlyList<CapturedFrame> frames, PixelRect selection)
    {
        for (int i = frames.Count - 1; i >= 0; i--)
            if (!frames[i].Bounds.Intersect(selection).IsEmpty) return i;
        throw new ArgumentException("The selection does not overlap a captured display.", nameof(selection));
    }

    /// <summary>Bounds all uncovered pixels. May include covered pixels in irregular layouts.</summary>
    public static PixelRect PossibleGaps(IReadOnlyList<CapturedFrame> frames, PixelRect area)
    {
        // Remove only complete edge strips so the remainder always fits in one rectangle.
        var gaps = area;
        for (int i = 0; i < frames.Count && !gaps.IsEmpty; i++)
        {
            var part = gaps.Intersect(frames[i].Bounds);
            if (part.IsEmpty) continue;
            if (part.Height == gaps.Height)
            {
                if (part.X == gaps.X) gaps = PixelRect.FromEdges(part.Right, gaps.Y, gaps.Right, gaps.Bottom);
                else if (part.Right == gaps.Right) gaps = PixelRect.FromEdges(gaps.X, gaps.Y, part.X, gaps.Bottom);
            }
            else if (part.Width == gaps.Width)
            {
                if (part.Y == gaps.Y) gaps = PixelRect.FromEdges(gaps.X, part.Bottom, gaps.Right, gaps.Bottom);
                else if (part.Bottom == gaps.Bottom) gaps = PixelRect.FromEdges(gaps.X, gaps.Y, gaps.Right, part.Y);
            }
        }
        return gaps.IsEmpty ? default : gaps;
    }

    public static CapturedFrame Compose(IReadOnlyList<CapturedFrame> frames, PixelRect selection)
    {
        // A full display is already an immutable, tightly packed capture. Only reuse it
        // when no later display could overwrite its pixels. Never retain a larger desktop for a crop.
        int last = LastVisibleIndex(frames, selection);
        if (frames[last].Bounds == selection) return frames[last];

        // Zeroed BGRX fills gaps between monitors with opaque black at the rendering boundary.
        byte[] pixels = new byte[CapturedFrame.ByteCount(selection)];
        for (int i = 0; i <= last; i++)
        {
            CapturedFrame frame = frames[i];
            PixelRect visible = frame.Bounds.Intersect(selection);
            if (visible.IsEmpty)
                continue;

            int rowBytes = visible.Width * CapturedFrame.BytesPerPixel;
            if (visible.Width == frame.Bounds.Width && visible.Width == selection.Width)
            {
                frame.Pixels.Span.Slice(Offset(frame.Bounds, visible.X, visible.Y), rowBytes * visible.Height)
                    .CopyTo(pixels.AsSpan(Offset(selection, visible.X, visible.Y)));
                continue;
            }
            for (int row = visible.Y; row < visible.Bottom; row++)
            {
                int source = Offset(frame.Bounds, visible.X, row);
                int destination = Offset(selection, visible.X, row);
                frame.Pixels.Span.Slice(source, rowBytes).CopyTo(pixels.AsSpan(destination, rowBytes));
            }
        }

        return new CapturedFrame(selection, pixels);
    }

    private static int Offset(PixelRect bounds, int x, int y) =>
        ((y - bounds.Y) * bounds.Width + (x - bounds.X)) * CapturedFrame.BytesPerPixel;
}
