namespace Pinora.Core;

public static class PinSnap
{
    public static PixelRect Align(PixelRect box, PixelRect work, IEnumerable<PixelRect> others, int distance)
    {
        int? x = null, y = null;
        void Try(ref int? best, int delta)
        {
            if (Math.Abs(delta) <= distance && (!best.HasValue || Math.Abs(delta) < Math.Abs(best.Value)))
                best = delta;
        }
        Try(ref x, work.X - box.X);
        Try(ref x, work.Right - box.Right);
        Try(ref y, work.Y - box.Y);
        Try(ref y, work.Bottom - box.Bottom);
        foreach (var other in others)
        {
            if (other.Bottom >= box.Y - distance && other.Y <= box.Bottom + distance)
            {
                Try(ref x, other.X - box.Right);
                Try(ref x, other.Right - box.X);
                Try(ref x, other.X - box.X);
                Try(ref x, other.Right - box.Right);
            }
            if (other.Right >= box.X - distance && other.X <= box.Right + distance)
            {
                Try(ref y, other.Y - box.Bottom);
                Try(ref y, other.Bottom - box.Y);
                Try(ref y, other.Y - box.Y);
                Try(ref y, other.Bottom - box.Bottom);
            }
        }
        return box with { X = box.X + (x ?? 0), Y = box.Y + (y ?? 0) };
    }
}
