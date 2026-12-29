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

    public static CapturedFrame Compose(IReadOnlyList<CapturedFrame> frames, PixelRect selection)
    {
        // A full display is already an immutable, tightly packed capture. Only reuse it
        // when no later display could overwrite its pixels. Never retain a larger desktop for a crop.
        int last = LastVisibleIndex(frames, selection);
        if (frames[last].Bounds == selection) return frames[last];

        // Zeroed BGRX fills gaps between monitors with opaque black at the rendering boundary.
        byte[] pixels = new byte[CapturedFrame.ByteCount(selection)];
        Copy(frames, last, selection, pixels, default);
        return new CapturedFrame(selection, pixels);
    }

    /// <summary>Overwrite a tightly packed BGRX region, including zeroes for gaps and empty tiles.</summary>
    public static void CopyRegion(IReadOnlyList<CapturedFrame> frames, PixelRect region, Span<byte> destination)
    {
        if (destination.Length != CapturedFrame.ByteCount(region))
            throw new ArgumentException("Pixel buffer length and region dimensions differ.", nameof(destination));
        Copy(frames, frames.Count - 1, region, destination, region);
    }

    private static void Copy(IReadOnlyList<CapturedFrame> frames, int last, PixelRect selection,
        Span<byte> pixels, PixelRect dirty)
    {
        for (int i = 0; i <= last; i++)
        {
            CapturedFrame frame = frames[i];
            PixelRect visible = frame.Bounds.Intersect(selection);
            if (visible.IsEmpty)
                continue;

            if (!dirty.IsEmpty)
                dirty = TrimOrClear(selection, pixels, dirty, visible);

            int rowBytes = visible.Width * CapturedFrame.BytesPerPixel;
            if (visible.Width == frame.Bounds.Width && visible.Width == selection.Width)
            {
                frame.Pixels.Span.Slice(Offset(frame.Bounds, visible.X, visible.Y), rowBytes * visible.Height)
                    .CopyTo(pixels[Offset(selection, visible.X, visible.Y)..]);
                continue;
            }
            for (int row = visible.Y; row < visible.Bottom; row++)
            {
                int source = Offset(frame.Bounds, visible.X, row);
                int destination = Offset(selection, visible.X, row);
                frame.Pixels.Span.Slice(source, rowBytes).CopyTo(pixels.Slice(destination, rowBytes));
            }
        }
        if (!dirty.IsEmpty)
            Clear(selection, pixels, dirty);
    }

    // Adjacent displays usually consume a tile edge by edge without any clearing.
    // If the remainder would split, clear it once before writing the next display.
    private static PixelRect TrimOrClear(PixelRect selection, Span<byte> pixels, PixelRect dirty, PixelRect visible)
    {
        var part = dirty.Intersect(visible);
        if (part.IsEmpty) return dirty;
        if (part.Height == dirty.Height)
        {
            if (part.X == dirty.X) return PixelRect.FromEdges(part.Right, dirty.Y, dirty.Right, dirty.Bottom);
            if (part.Right == dirty.Right) return PixelRect.FromEdges(dirty.X, dirty.Y, part.X, dirty.Bottom);
        }
        if (part.Width == dirty.Width)
        {
            if (part.Y == dirty.Y) return PixelRect.FromEdges(dirty.X, part.Bottom, dirty.Right, dirty.Bottom);
            if (part.Bottom == dirty.Bottom) return PixelRect.FromEdges(dirty.X, dirty.Y, dirty.Right, part.Y);
        }
        Clear(selection, pixels, dirty);
        return default;
    }

    private static void Clear(PixelRect selection, Span<byte> pixels, PixelRect dirty)
    {
        int rowBytes = dirty.Width * CapturedFrame.BytesPerPixel;
        if (dirty.Width == selection.Width)
            pixels.Slice(Offset(selection, dirty.X, dirty.Y), rowBytes * dirty.Height).Clear();
        else
            for (int y = dirty.Y; y < dirty.Bottom; y++)
                pixels.Slice(Offset(selection, dirty.X, y), rowBytes).Clear();
    }

    private static int Offset(PixelRect bounds, int x, int y) =>
        ((y - bounds.Y) * bounds.Width + (x - bounds.X)) * CapturedFrame.BytesPerPixel;
}
