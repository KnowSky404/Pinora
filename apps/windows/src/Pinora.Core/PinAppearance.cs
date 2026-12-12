namespace Pinora.Core;

public enum PinChange { Clockwise, Counterclockwise, Horizontal, Vertical, Grayscale, Invert, ResetOrientation }

/// <summary>Mirror the original first, then rotate clockwise. Flips are relative to the displayed axes.</summary>
public readonly record struct PinAppearance(int Turns, bool Mirror, bool Gray, bool Inverted)
{
    public PinAppearance Apply(PinChange change) => change switch
    {
        PinChange.Clockwise => this with { Turns = (Turns + 1) % 4 },
        PinChange.Counterclockwise => this with { Turns = (Turns + 3) % 4 },
        PinChange.Horizontal => this with { Mirror = !Mirror, Turns = (4 - Turns) % 4 },
        PinChange.Vertical => this with { Mirror = !Mirror, Turns = (6 - Turns) % 4 },
        PinChange.Grayscale => this with { Gray = !Gray },
        PinChange.Invert => this with { Inverted = !Inverted },
        PinChange.ResetOrientation => this with { Mirror = false, Turns = 0 },
        _ => throw new ArgumentOutOfRangeException(nameof(change))
    };

    public (int Width, int Height) Size(int width, int height) => Turns % 2 == 0 ? (width, height) : (height, width);

    public byte[] TransformBgra(ReadOnlySpan<byte> source, int width, int height, CancellationToken token)
    {
        if (source.Length != CapturedFrame.ByteCount(new(0, 0, width, height)))
            throw new ArgumentException("Unexpected BGRA length.", nameof(source));
        token.ThrowIfCancellationRequested();
        var result = new byte[source.Length];
        var (w, h) = Size(width, height);
        for (int y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                var (sx, sy) = Turns switch
                {
                    0 => (x, y),
                    1 => (y, height - 1 - x),
                    2 => (width - 1 - x, height - 1 - y),
                    3 => (width - 1 - y, x),
                    _ => throw new InvalidOperationException("Invalid rotation.")
                };
                if (Mirror)
                    sx = width - 1 - sx;
                int i = (sy * width + sx) * 4;
                int j = (y * w + x) * 4;
                byte b = source[i], g = source[i + 1], r = source[i + 2];
                if (Gray)
                    b = g = r = (byte)((2126 * r + 7152 * g + 722 * b + 5000) / 10000);
                result[j] = Inverted ? (byte)(255 - b) : b;
                result[j + 1] = Inverted ? (byte)(255 - g) : g;
                result[j + 2] = Inverted ? (byte)(255 - r) : r;
                result[j + 3] = source[i + 3];
            }
        }
        return result;
    }
}
