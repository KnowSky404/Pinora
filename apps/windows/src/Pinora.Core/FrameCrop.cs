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
        ((y - bounds.Y) * bounds.Width + x - bounds.X) * CapturedFrame.BytesPerPixel;
}
