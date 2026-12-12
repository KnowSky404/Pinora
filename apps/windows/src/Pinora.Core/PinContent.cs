using System.Buffers.Binary;
using System.Globalization;

namespace Pinora.Core;

public static class PinContent
{
    public static PixelColor? Color(string text)
    {
        string value = text.Trim();
        if (value.Length is 4 or 7 && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit))
        {
            int width = (value.Length - 1) / 3;
            byte Channel(int i) => (byte)(int.Parse(value.AsSpan(1 + i * width, width), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture) * (width == 1 ? 17 : 1));
            return new(Channel(0), Channel(1), Channel(2));
        }
        if (value.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && value.EndsWith(')') &&
            value[4..^1].Split(',') is [var r, var g, var b] &&
            byte.TryParse(r, out var red) && byte.TryParse(g, out var green) && byte.TryParse(b, out var blue))
            return new(red, green, blue);
        return null;
    }

    public static string DisplayText(string source)
    {
        if (source.Length > 4096 || string.IsNullOrWhiteSpace(source) || source.Contains('\0'))
            throw new InvalidDataException();
        string text = source.Trim().ReplaceLineEndings("\n");
        if (text.Count(c => c == '\n') >= 128)
            throw new InvalidDataException();
        return text;
    }

    public static byte[] BitmapFile(ReadOnlySpan<byte> dib)
    {
        if (dib.Length is < 40 or > GifPlan.MaxBytes - 14)
            throw new InvalidDataException();
        int header = BinaryPrimitives.ReadInt32LittleEndian(dib);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(dib[16..]);
        int depth = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        int colors = BinaryPrimitives.ReadInt32LittleEndian(dib[32..]);
        if (header is not (40 or 52 or 56 or 108 or 124) || depth is not (1 or 4 or 8 or 16 or 24 or 32) ||
            compression is not (0 or 3) || colors is < 0 or > 256)
            throw new InvalidDataException();
        if (colors == 0 && depth <= 8)
            colors = 1 << depth;
        int offset = header + 4 * colors + (compression == 3 && header == 40 ? 12 : 0);
        if (offset >= dib.Length)
            throw new InvalidDataException();
        byte[] file = new byte[dib.Length + 14];
        "BM"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), offset + 14);
        dib.CopyTo(file.AsSpan(14));
        return file;
    }

    public static byte[] FirstTiffPage(ReadOnlySpan<byte> data)
    {
        if (data.Length < 14 || data.Length > GifPlan.MaxBytes ||
            data is not ([73, 73, 42, 0, ..] or [77, 77, 0, 42, ..]))
            throw new InvalidDataException();
        bool little = data[0] == 73;
        int start = little ? BinaryPrimitives.ReadInt32LittleEndian(data[4..]) : BinaryPrimitives.ReadInt32BigEndian(data[4..]);
        if (start < 8 || start > data.Length - 6)
            throw new InvalidDataException();
        int entries = little ? BinaryPrimitives.ReadUInt16LittleEndian(data[start..]) :
            BinaryPrimitives.ReadUInt16BigEndian(data[start..]);
        if (entries is 0 or > 1024 || data.Length - start < entries * 12 + 6)
            throw new InvalidDataException();
        var page = data.ToArray();
        page.AsSpan(start + 2 + 12 * entries, 4).Clear();
        return page;
    }

    public static byte[] Icon(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || !data.StartsWith(new byte[] { 0, 0, 1, 0 }))
            throw new InvalidDataException();
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        int end = 6 + count * 16;
        if (count == 0 || end > data.Length)
            throw new InvalidDataException();
        int best = -1, selected = 0, size = 0, start = 0;
        for (int i = 6; i < end; i += 16)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(data[(i + 12)..]);
            int bytes = BinaryPrimitives.ReadInt32LittleEndian(data[(i + 8)..]);
            int depth = BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 6)..]);
            int width = data[i] == 0 ? 256 : data[i];
            int height = data[i + 1] == 0 ? 256 : data[i + 1];
            if (depth > 32 || offset < end || bytes <= 0 || bytes > data.Length - offset)
                throw new InvalidDataException();
            int score = depth * 65537 + width * height;
            if (score >= best)
                (best, selected, size, start) = (score, i, bytes, offset);
        }
        var result = new byte[22 + size];
        result[2] = result[4] = 1;
        data.Slice(selected, 16).CopyTo(result.AsSpan(6));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(18), 22);
        data.Slice(start, size).CopyTo(result.AsSpan(22));
        return result;
    }
}
