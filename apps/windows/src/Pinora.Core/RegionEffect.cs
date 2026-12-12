namespace Pinora.Core;

public enum EffectKind { Mosaic, Blur }

/// <summary>Processes a tightly packed premultiplied four-channel crop in place.</summary>
public static class RegionEffect
{
    public const int MaxPixels = 64 * 1024 * 1024 / 4;

    public static void Apply(byte[] pixels, int width, int height, EffectKind kind, int size, CancellationToken token)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels ||
            width * height * 4 != pixels.Length || size is < 1 or > 128)
            throw new ArgumentException("Invalid effect size or pixel buffer.");
        token.ThrowIfCancellationRequested();
        if (kind == EffectKind.Blur)
        {
            var scratch = new byte[pixels.Length];
            Pass(pixels, scratch, width, height, 4, width * 4, size, token);
            Pass(scratch, pixels, height, width, width * 4, 4, size, token);
        }
        else if (kind == EffectKind.Mosaic)
            Mosaic(pixels, width, height, Math.Max(2, size), token);
        else
            throw new ArgumentOutOfRangeException(nameof(kind));
    }

    private static void Mosaic(byte[] pixels, int width, int height, int block, CancellationToken token)
    {
        Span<int> sums = stackalloc int[4];
        for (int top = 0; top < height; top += block)
        for (int left = 0; left < width; left += block)
        {
            token.ThrowIfCancellationRequested();
            int right = Math.Min(left + block, width), bottom = Math.Min(top + block, height);
            int count = (right - left) * (bottom - top);
            sums.Clear();
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            for (int c = 0; c < 4; c++)
                sums[c] += pixels[(y * width + x) * 4 + c];
            for (int c = 0; c < 4; c++)
                sums[c] = (sums[c] + count / 2) / count;
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            for (int c = 0; c < 4; c++)
                pixels[(y * width + x) * 4 + c] = (byte)sums[c];
        }
    }

    private static void Pass(byte[] input, byte[] output, int length, int rows, int step, int pitch,
        int radius, CancellationToken token)
    {
        for (int row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            for (int channel = 0; channel < 4; channel++)
            {
                int origin = row * pitch + channel;
                int sum = 0, left = 0, right = 0;
                for (int i = 0; i < length; i++)
                {
                    if ((i & 4095) == 0)
                        token.ThrowIfCancellationRequested();
                    while (right < length && right <= i + radius)
                        sum += input[origin + step * right++];
                    if (left < i - radius)
                        sum -= input[origin + step * left++];
                    output[origin + step * i] = (byte)Math.Round((double)sum / (right - left));
                }
            }
        }
    }
}
