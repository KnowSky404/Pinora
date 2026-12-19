using System.Text;

namespace Pinora.Core;

public sealed record TextFragment(string Text, PixelRect Bounds, int Line = 0);
public sealed record Recognition(string Text, string? Language, IReadOnlyList<TextFragment> Words)
{
    public const int MaxBytes = 256 * 1024;
    public const int MaxWords = 4096;

    public static bool Fits(int width, int height) => width is > 0 and <= 8192 && height is > 0 and <= 8192 &&
        (long)width * height <= 16 * 1024 * 1024;

    public static PixelRect? ClipWord(double x, double y, double w, double h, int width, int height)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h) ||
            w <= 0 || h <= 0 || width <= 0 || height <= 0)
            return null;
        var box = PixelRect.FromEdges((int)Math.Clamp(Math.Floor(x), 0, width),
            (int)Math.Clamp(Math.Floor(y), 0, height), (int)Math.Clamp(Math.Ceiling(x + w), 0, width),
            (int)Math.Clamp(Math.Ceiling(y + h), 0, height));
        return box.IsEmpty ? null : box;
    }

    public static string NormalizeLine(string value)
    {
        var line = value.Trim();
        var output = new StringBuilder(line.Length);
        bool previous = false;
        int gap = -1, i = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                if (gap < 0)
                    gap = i;
            }
            else
            {
                bool cjk = rune.Value is >= 0x3400 and <= 0x9fff or >= 0xf900 and <= 0xfaff or
                    >= 0x20000 and <= 0x2fa1f or >= 0x30000 and <= 0x323af ||
                    rune.IsBmp && "、。，．！？；：「」『』《》〈〉（）【】〔〕".Contains((char)rune.Value);
                if (gap >= 0 && !(previous && cjk))
                    output.Append(line, gap, i - gap);
                gap = -1;
                output.Append(line, i, rune.Utf16SequenceLength);
                previous = cjk;
            }
            i += rune.Utf16SequenceLength;
        }
        return output.ToString();
    }
}
