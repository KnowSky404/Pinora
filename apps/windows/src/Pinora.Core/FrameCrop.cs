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
        foreach (var (offset, source) in Segments(frames, selection))
            source.Span.CopyTo(pixels.AsSpan(offset));
        return new CapturedFrame(selection, pixels);
    }

    /// <summary>Write these BGRX slices in order at their byte offsets in a zeroed selection buffer.</summary>
    public static IEnumerable<(int Offset, ReadOnlyMemory<byte> Pixels)> Segments(
        IReadOnlyList<CapturedFrame> frames, PixelRect selection)
    {
        _ = CapturedFrame.ByteCount(selection);
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            var visible = frame.Bounds.Intersect(selection);
            if (visible.IsEmpty) continue;

            int rows = visible.Width == frame.Bounds.Width && visible.Width == selection.Width ? visible.Height : 1;
            int bytes = visible.Width * rows * CapturedFrame.BytesPerPixel;
            for (int y = visible.Y; y < visible.Bottom; y += rows)
                yield return (Offset(selection, visible.X, y), frame.Pixels.Slice(Offset(frame.Bounds, visible.X, y), bytes));
        }
    }

    private static int Offset(PixelRect bounds, int x, int y) =>
        ((y - bounds.Y) * bounds.Width + (x - bounds.X)) * CapturedFrame.BytesPerPixel;
}
