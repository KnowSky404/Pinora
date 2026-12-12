using System.Buffers.Binary;

namespace Pinora.Core;

public static class Targa
{
    public static (byte[] Pixels, int Width, int Height) Decode(byte[] data, long budget, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (data.Length is < 18 or > GifPlan.MaxBytes)
            throw new InvalidDataException();
        int Short(int i) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i));
        int width = Short(12), height = Short(14), depth = data[16], descriptor = data[17];
        int mapStart = Short(3), entries = Short(5), mapDepth = data[7], type = data[2];
        bool mapped = type is 1 or 9, gray = type is 3 or 11;
        int colorDepth = mapped ? mapDepth : depth;
        int attributes = descriptor & 15;
        if (width is 0 or > 16384 || height is 0 or > 16384 || (long)width * height > Math.Min(budget, CapturedFrame.MaxPixels)
            || type is not (1 or 2 or 3 or 9 or 10 or 11) || descriptor >= 64 || data[1] > 1
            || (data[1] == 1 && mapDepth is not (15 or 16 or 24 or 32))
            || (mapped && (data[1] != 1 || entries == 0 || depth is not (8 or 16) || depth > mapDepth))
            || (gray ? (colorDepth, attributes) is not ((8, 0 or 8) or (16, 8))
                : (colorDepth, attributes) is not ((15, 0) or (16, 0 or 1) or (24, 0) or (32, 0 or 8))))
            throw new InvalidDataException();

        int limit = data.Length, alpha = attributes is 1 or 8 ? 3 : 0;
        if (data.AsSpan().EndsWith("TRUEVISION-XFILE.\0"u8))
        {
            limit -= 26;
            if (limit < 18)
                throw new InvalidDataException();
            int extension = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(limit));
            int directory = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(limit + 4));
            if (extension != 0)
            {
                if (extension < 18 || extension > limit - 495 || Short(extension) != 495)
                    throw new InvalidDataException();
                alpha = data[extension + 494];
                if (alpha > 4)
                    throw new InvalidDataException();
                limit = extension;
            }
            if (directory != 0)
            {
                if (directory < 18 || directory > data.Length - 28)
                    throw new InvalidDataException();
                limit = Math.Min(directory, limit);
            }
        }
        int stride = (depth + 7) / 8, palette = 18 + data[0], mapStride = (mapDepth + 7) / 8;
        int pos = palette + (data[1] == 1 ? entries * mapStride : 0);
        int count = width * height;
        if (pos >= limit || (type < 9 && count > (limit - pos) / stride))
            throw new InvalidDataException();
        var pixels = new byte[count * 4];
        int run = 0, source = 0;
        bool same = false;
        for (int i = 0; i < count; i++)
        {
            if ((i & 4095) == 0)
                token.ThrowIfCancellationRequested();
            bool newPacket = run == 0;
            if (newPacket)
            {
                if (pos >= limit)
                    throw new InvalidDataException();
                int tag = type >= 9 ? data[pos++] : 0;
                same = tag >= 128;
                run = (tag & 127) + 1;
                if (run > count - i)
                    throw new InvalidDataException();
            }
            run--;
            if (newPacket || !same)
            {
                if (pos > limit - stride)
                    throw new InvalidDataException();
                source = pos;
                if (mapped)
                {
                    int index = (depth == 8 ? data[pos] : Short(pos)) - mapStart;
                    if (index < 0 || index >= entries)
                        throw new InvalidDataException();
                    source = palette + index * mapStride;
                }
                pos += stride;
            }
            int x = i % width, y = i / width;
            if ((descriptor & 16) != 0) x = width - 1 - x;
            if ((descriptor & 32) == 0) y = height - 1 - y;
            int dest = (y * width + x) * 4;
            int a = alpha < 3 ? 255 : gray && depth == 16 ? data[source + 1] :
                colorDepth == 16 ? (Short(source) & 0x8000) == 0 ? 0 : 255 :
                colorDepth == 32 ? data[source + 3] : 255;
            for (int c = 0; c < 3; c++)
            {
                int v = gray ? data[source] : colorDepth >= 24 ? data[source + c] :
                    ((Short(source) >> (5 * c)) & 31) * 255 / 31;
                pixels[dest + c] = (byte)(alpha == 4 ? a == 0 ? 0 : Math.Min(255, (v * 255 + a / 2) / a) : v);
            }
            pixels[dest + 3] = (byte)a;
        }
        return (pixels, width, height);
    }
}
