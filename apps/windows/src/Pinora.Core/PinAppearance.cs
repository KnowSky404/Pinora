using System.Runtime.InteropServices;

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

    public PixelRect TransformBounds(PixelRect region, int width, int height)
    {
        _ = CapturedFrame.ByteCount(new(0, 0, width, height));
        if (region.IsEmpty || region.X < 0 || region.Y < 0 || region.X > width - region.Width || region.Y > height - region.Height)
            throw new ArgumentOutOfRangeException(nameof(region));
        if (Mirror) region = region with { X = width - region.Right };
        return Turns switch
        {
            0 => region,
            1 => new(height - region.Bottom, region.X, region.Height, region.Width),
            2 => new(width - region.Right, height - region.Bottom, region.Width, region.Height),
            3 => new(region.Y, width - region.Right, region.Height, region.Width),
            _ => throw new InvalidOperationException("Invalid rotation.")
        };
    }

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
        var pixels = MemoryMarshal.Cast<byte, uint>(source);
        var target = MemoryMarshal.Cast<byte, uint>(result);
        for (int row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            // A source row becomes a line in the destination. Mirroring reverses that line.
            int y = firstRow + row;
            var (start, step) = Turns switch
            {
                0 => (y * width, 1),
                1 => (height - 1 - y, height),
                2 => ((height - y) * width - 1, -1),
                3 => ((width - 1) * height + y, -height),
                _ => throw new InvalidOperationException("Invalid rotation.")
            };
            if (Mirror) (start, step) = (start + (width - 1) * step, -step);

            if (!Gray && !Inverted)
            {
                foreach (uint pixel in pixels.Slice(row * width, width))
                {
                    target[start] = pixel;
                    start += step;
                }
                continue;
            }
            for (int column = 0; column < width; column++)
            {
                int i = (row * width + column) * 4;
                int j = (start + column * step) * 4;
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
