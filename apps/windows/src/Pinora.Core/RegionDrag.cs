namespace Pinora.Core;

[Flags]
public enum RegionHandle { New = 0, Move = 1, Left = 2, Top = 4, Right = 8, Bottom = 16 }

/// <summary>Immutable drag snapshot. Mouse coordinates and all constraints are physical pixels.</summary>
public readonly record struct RegionDrag(PixelRect Original, PixelPoint Origin, PixelRect Desktop, int Grip)
{
    public RegionHandle Handle
    {
        get
        {
            if (!Original.Contains(Origin))
                return RegionHandle.New;

            int horizontal = Math.Min(Grip, Original.Width / 3);
            int vertical = Math.Min(Grip, Original.Height / 3);
            RegionHandle handle = RegionHandle.New;
            if (Origin.X - Original.X < horizontal)
                handle |= RegionHandle.Left;
            if (Original.Right - 1 - Origin.X < horizontal)
                handle |= RegionHandle.Right;
            if (Origin.Y - Original.Y < vertical)
                handle |= RegionHandle.Top;
            if (Original.Bottom - 1 - Origin.Y < vertical)
                handle |= RegionHandle.Bottom;
            return handle == RegionHandle.New ? RegionHandle.Move : handle;
        }
    }

    public PixelRect At(PixelPoint pointer)
    {
        int x = Math.Clamp(pointer.X, Desktop.X, Desktop.Right - 1);
        int y = Math.Clamp(pointer.Y, Desktop.Y, Desktop.Bottom - 1);
        RegionHandle handle = Handle;
        if (handle == RegionHandle.New)
            return PixelRect.FromPointerDrag(Origin, new(x, y));

        if (handle != RegionHandle.Move)
        {
            return PixelRect.FromEdges(
                handle.HasFlag(RegionHandle.Left) ? Math.Min(x, Original.Right - 1) : Original.X,
                handle.HasFlag(RegionHandle.Top) ? Math.Min(y, Original.Bottom - 1) : Original.Y,
                handle.HasFlag(RegionHandle.Right) ? Math.Max(x + 1, Original.X + 1) : Original.Right,
                handle.HasFlag(RegionHandle.Bottom) ? Math.Max(y + 1, Original.Y + 1) : Original.Bottom);
        }

        return Original with
        {
            X = Math.Clamp(Original.X + x - Origin.X, Desktop.X, Desktop.Right - Original.Width),
            Y = Math.Clamp(Original.Y + y - Origin.Y, Desktop.Y, Desktop.Bottom - Original.Height)
        };
    }
}
