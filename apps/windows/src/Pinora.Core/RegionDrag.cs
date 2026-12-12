namespace Pinora.Core;

/// <summary>Immutable drag snapshot. Mouse coordinates and all constraints are physical pixels.</summary>
public readonly record struct RegionDrag(PixelRect Original, PixelPoint Origin, PixelRect Desktop, int Grip)
{
    public PixelRect At(PixelPoint pointer)
    {
        int x = Math.Clamp(pointer.X, Desktop.X, Desktop.Right - 1);
        int y = Math.Clamp(pointer.Y, Desktop.Y, Desktop.Bottom - 1);
        if (Original.IsEmpty || !Original.Contains(Origin))
            return PixelRect.FromPointerDrag(Origin, new(x, y));

        bool left = Origin.X - Original.X < Math.Min(Grip, Original.Width / 3);
        bool right = Original.Right - 1 - Origin.X < Math.Min(Grip, Original.Width / 3);
        bool top = Origin.Y - Original.Y < Math.Min(Grip, Original.Height / 3);
        bool bottom = Original.Bottom - 1 - Origin.Y < Math.Min(Grip, Original.Height / 3);
        if (left || right || top || bottom)
        {
            return PixelRect.FromEdges(
                left ? Math.Min(x, Original.Right - 1) : Original.X,
                top ? Math.Min(y, Original.Bottom - 1) : Original.Y,
                right ? Math.Max(x + 1, Original.X + 1) : Original.Right,
                bottom ? Math.Max(y + 1, Original.Y + 1) : Original.Bottom);
        }

        return Original with
        {
            X = Math.Clamp(Original.X + x - Origin.X, Desktop.X, Desktop.Right - Original.Width),
            Y = Math.Clamp(Original.Y + y - Origin.Y, Desktop.Y, Desktop.Bottom - Original.Height)
        };
    }
}
