namespace Pinora.Core;

public enum SampleFormat { Hex, LowerHex, Rgb, Hsl, Hsv, Hsi }

public readonly record struct PixelColor(byte R, byte G, byte B)
{
    public static PixelColor? Read(CapturedFrame frame, PixelPoint point)
    {
        var bounds = frame.Bounds;
        if (!bounds.Contains(point))
            return null;
        int offset = (point.Y - bounds.Y) * frame.Stride + (point.X - bounds.X) * CapturedFrame.BytesPerPixel;
        var pixel = frame.Pixels.Span[offset..];
        return new(pixel[2], pixel[1], pixel[0]);
    }

    public string Format(SampleFormat format)
    {
        if (format == SampleFormat.Hex)
            return $"#{R:X2}{G:X2}{B:X2}";
        if (format == SampleFormat.LowerHex)
            return $"#{R:x2}{G:x2}{B:x2}";
        if (format == SampleFormat.Rgb)
            return $"rgb({R}, {G}, {B})";

        double max = Math.Max(R, Math.Max(G, B));
        double min = Math.Min(R, Math.Min(G, B));
        double range = max - min;
        double hue = range == 0 ? 0 : max == R ? 60 * (G - B) / range :
            max == G ? 60 * (2 + (B - R) / range) : 60 * (4 + (R - G) / range);
        double sum = R + G + B;
        double total = max + min;
        return format switch
        {
            SampleFormat.Hsl => Model("hsl", hue, "deg", range == 0 ? 0 : range / Math.Min(total, 510 - total), total / 510),
            SampleFormat.Hsv => Model("hsv", hue, "°", max == 0 ? 0 : range / max, max / 255),
            SampleFormat.Hsi => Model("hsi", Math.Atan2(Math.Sqrt(3) * (G - B), 2 * R - G - B) * 180 / Math.PI,
                "°", sum == 0 ? 0 : (sum - 3 * min) / sum, sum / 765),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    private static string Model(string name, double hue, string unit, double saturation, double level)
    {
        static double Round(double n) => Math.Round(n + 1e-12, 1, MidpointRounding.AwayFromZero);
        double degrees = Round(hue < 0 ? hue + 360 : hue) % 360;
        return FormattableString.Invariant(
            $"{name}({degrees}{unit}, {Round(saturation * 100)}%, {Round(level * 100)}%)");
    }
}
