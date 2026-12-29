namespace Pinora.Core;

/// <summary>Composite premultiplied BGRA onto a rounded card and an optional opaque backdrop.</summary>
public readonly record struct OutputStyle(int Radius, int Border, int Shadow, PixelColor Edge, PixelColor? Background,
    PixelColor Shade, int Opacity)
{
    public (byte[] Pixels, int Width, int Height) Apply(byte[] source, int width, int height, CancellationToken token)
    {
        if (source.Length != CapturedFrame.ByteCount(new(0, 0, width, height)))
            throw new InvalidDataException("Invalid source.");
        return Render(width, height, token, source, null);
    }

    public (byte[] Pixels, int Width, int Height) ApplyRows(int width, int height, CancellationToken token,
        Action<int, int, byte[]> readRows) =>
        Render(width, height, token, null, readRows ?? throw new ArgumentNullException(nameof(readRows)));

    private int Padding => Border + Shadow;

    public (int Width, int Height) Measure(int width, int height) =>
        Measure(width, height, default, out _);

    private (int Width, int Height) Measure(int width, int height, CancellationToken token, out int byteCount)
    {
        if (Radius is < 0 or > 16384 || Border is < 0 or > 1024 || Shadow is < 0 or > 1024 ||
            Opacity is < 0 or > 100)
            throw new InvalidDataException("Invalid style.");
        _ = CapturedFrame.ByteCount(new(0, 0, width, height));
        int pad = Padding;
        int w = width + 2 * pad, h = height + 2 * pad;
        token.ThrowIfCancellationRequested();
        byteCount = CapturedFrame.ByteCount(new(0, 0, w, h));
        return (w, h);
    }

    private (byte[] Pixels, int Width, int Height) Render(int width, int height, CancellationToken token,
        byte[]? full, Action<int, int, byte[]>? readRows)
    {
        var (w, h) = Measure(width, height, token, out int byteCount);
        int pad = Padding;
        var result = new byte[byteCount];
        int rows = full != null ? height : Math.Min(height, Math.Max(1, 262144 / width));
        var source = full ?? new byte[width * rows * 4];
        double r = Math.Min(Radius, Math.Min(width, height) / 2.0);
        for (int y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            int row = y - pad;
            if (readRows != null && row >= 0 && row < height && row % rows == 0)
            {
                readRows(row, Math.Min(rows, height - row), source);
                token.ThrowIfCancellationRequested();
            }
            double dy = Math.Abs(y + 0.5 - h / 2.0) - height / 2.0 + r;
            for (int x = 0; x < w; x++)
            {
                double dx = Math.Abs(x + 0.5 - w / 2.0) - width / 2.0 + r;
                double distance = Math.Sqrt(Math.Pow(Math.Max(dx, 0), 2) + Math.Pow(Math.Max(dy, 0), 2))
                    + Math.Min(Math.Max(dx, dy), 0) - r;
                double fill = Math.Clamp(.5 - distance, 0, 1);
                double edge = Math.Clamp(Border + .5 - distance, 0, 1) - fill;
                double shadow = Shadow == 0 ? 0 : (1 - fill - edge) * Opacity / 100 *
                    Math.Clamp(1 - (distance - Border) / Shadow, 0, 1);
                int i = (y * w + x) * 4;
                int p = ((row % rows) * width + x - pad) * 4;
                bool inside = x >= pad && y >= pad && x < w - pad && y < h - pad;
                double alpha = (inside ? source[p + 3] * fill / 255 : 0) + edge + shadow;
                var bg = Background.GetValueOrDefault();
                byte Channel(int channel, byte border, byte shade, byte matte) =>
                    (byte)Math.Clamp(Math.Round((inside ? source[p + channel] * fill : 0)
                        + border * edge + shade * shadow + matte * (1 - alpha)), 0, 255);
                result[i] = Channel(0, Edge.B, Shade.B, bg.B);
                result[i + 1] = Channel(1, Edge.G, Shade.G, bg.G);
                result[i + 2] = Channel(2, Edge.R, Shade.R, bg.R);
                result[i + 3] = Background != null ? (byte)255 : (byte)Math.Clamp(Math.Round(alpha * 255), 0, 255);
            }
        }
        return (result, w, h);
    }
}
