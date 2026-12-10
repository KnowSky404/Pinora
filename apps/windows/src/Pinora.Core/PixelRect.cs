namespace Pinora.Core;

public readonly record struct PixelPoint(int X, int Y);

/// <summary>A half-open rectangle in physical virtual-desktop pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => checked(X + Width);
    public int Bottom => checked(Y + Height);
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;

    public bool Contains(PixelPoint point) =>
        !IsEmpty && point.X >= X && point.X < Right && point.Y >= Y && point.Y < Bottom;

    public PixelRect Intersect(PixelRect other)
    {
        int left = Math.Max(X, other.X);
        int top = Math.Max(Y, other.Y);
        int right = Math.Min(Right, other.Right);
        int bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? default : FromEdges(left, top, right, bottom);
    }

    public static PixelRect FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, checked(right - left), checked(bottom - top));

    public static PixelRect FromPointerDrag(PixelPoint start, PixelPoint end) =>
        FromEdges(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            checked(Math.Max(start.X, end.X) + 1), checked(Math.Max(start.Y, end.Y) + 1));

    public static PixelRect Enclose(IEnumerable<PixelRect> rectangles)
    {
        PixelRect[] valid = rectangles.Where(rectangle => !rectangle.IsEmpty).ToArray();
        if (valid.Length == 0)
            throw new ArgumentException("At least one display is required.", nameof(rectangles));

        return FromEdges(valid.Min(r => r.X), valid.Min(r => r.Y),
            valid.Max(r => r.Right), valid.Max(r => r.Bottom));
    }
}
