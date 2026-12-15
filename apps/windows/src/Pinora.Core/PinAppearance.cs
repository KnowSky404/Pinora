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
        TransformRows(source, width, height, 0, result, token);
        return result;
    }

    // Source is a contiguous band of complete rows. Destination always represents
    // the whole transformed image, including when a band becomes a column.
    public void TransformRows(ReadOnlySpan<byte> source, int width, int height, int firstRow,
        Span<byte> result, CancellationToken token)
    {
        if (result.Length != CapturedFrame.ByteCount(new(0, 0, width, height)) || source.Overlaps(result))
            throw new ArgumentException("Expected a separate full-size destination.", nameof(result));
        int stride = width * 4;
        int rows = source.Length / stride;
        if (source.Length % stride != 0 || rows == 0 || firstRow < 0 || firstRow > height - rows)
            throw new ArgumentException("Expected complete rows within the source image.", nameof(source));
        int w = Size(width, height).Width;
        for (int row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            int sy = firstRow + row;
            for (int column = 0; column < width; column++)
            {
                int sx = Mirror ? width - 1 - column : column;
                var (x, y) = Turns switch
                {
                    0 => (sx, sy),
                    1 => (height - 1 - sy, sx),
                    2 => (width - 1 - sx, height - 1 - sy),
                    3 => (sy, width - 1 - sx),
                    _ => throw new InvalidOperationException("Invalid rotation.")
                };
                int i = (row * width + column) * 4;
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
    }
}
