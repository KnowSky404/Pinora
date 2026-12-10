namespace Pinora.Core;

/// <summary>Owns one top-down, tightly packed BGRX frame. Readers ignore the reserved byte.</summary>
public sealed class CapturedFrame
{
    public const int BytesPerPixel = 4;
    public const long MaxPixels = 48_000_000;

    public CapturedFrame(PixelRect bounds, byte[] ownedPixels)
    {
        ArgumentNullException.ThrowIfNull(ownedPixels);
        if (ownedPixels.Length != ByteCount(bounds))
            throw new ArgumentException("Pixel buffer length and frame dimensions differ.", nameof(ownedPixels));

        Bounds = bounds;
        Pixels = ownedPixels;
    }

    public PixelRect Bounds { get; }
    public ReadOnlyMemory<byte> Pixels { get; }
    public int Stride => Bounds.Width * BytesPerPixel;

    public static int ByteCount(PixelRect bounds)
    {
        if (bounds.Area is <= 0 or > MaxPixels)
            throw new ArgumentOutOfRangeException(nameof(bounds), "Image size exceeds the capture limit.");

        return checked((int)bounds.Area * BytesPerPixel);
    }
}
