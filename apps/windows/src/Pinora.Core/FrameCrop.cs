namespace Pinora.Core;

public static class FrameCrop
{
    public static CapturedFrame Compose(IReadOnlyList<CapturedFrame> frames, PixelRect selection)
    {
        if (!frames.Any(frame => !frame.Bounds.Intersect(selection).IsEmpty))
            throw new ArgumentException("The selection does not overlap a captured display.", nameof(selection));

        // Zeroed BGRX fills gaps between monitors with opaque black at the rendering boundary.
        byte[] pixels = new byte[CapturedFrame.ByteCount(selection)];
        foreach (CapturedFrame frame in frames)
        {
            PixelRect visible = frame.Bounds.Intersect(selection);
            if (visible.IsEmpty)
                continue;

            int rowBytes = visible.Width * CapturedFrame.BytesPerPixel;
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
