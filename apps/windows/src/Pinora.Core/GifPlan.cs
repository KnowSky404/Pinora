using System.Buffers.Binary;

namespace Pinora.Core;

public sealed record GifStep(PixelRect Region, int Delay, int Disposal, bool Transparent);

/// <summary>Validate the GIF block structure and decoded canvas budget before invoking WIC.</summary>
public sealed record GifPlan(int Width, int Height, int? Repeat, IReadOnlyList<GifStep> Frames,
    uint Background, int EncodedLength, bool FirstOnly)
{
    public const int MaxBytes = 32 * 1024 * 1024;
    public const int MaxFrames = 256;

    public static GifPlan Inspect(byte[] data, long pixelBudget, CancellationToken token)
    {
        if (data.Length is < 13 or > MaxBytes ||
            !(data.AsSpan().StartsWith("GIF89a"u8) || data.AsSpan().StartsWith("GIF87a"u8)))
            throw new InvalidDataException("Invalid GIF header.");
        int position = 6;
        int Take(int count)
        {
            if (position > data.Length - count)
                throw new InvalidDataException("Truncated GIF.");
            int start = position;
            position += count;
            return start;
        }
        int Byte() => data[Take(1)];
        int Word() => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(Take(2), 2));
        void Blocks()
        {
            int length;
            while ((length = Byte()) > 0)
            {
                token.ThrowIfCancellationRequested();
                Take(length);
            }
        }
        int width = Word(), height = Word();
        long pixels = (long)width * height;
        if (pixels < 1 || pixels > pixelBudget || width > 16384 || height > 16384)
            throw new InvalidDataException("GIF canvas exceeds the pin budget.");
        int flags = Byte(), backgroundIndex = Byte();
        Take(1);
        uint background = 0;
        if ((flags & 128) != 0)
        {
            int count = 2 << (flags & 7);
            int colors = Take(count * 3);
            if (backgroundIndex < count)
            {
                int i = colors + backgroundIndex * 3;
                background = 0xff000000u | ((uint)data[i] << 16) | ((uint)data[i + 1] << 8) | data[i + 2];
            }
        }
        int? repeat = 0;
        int delay = 0, disposal = 0;
        bool transparent = false;
        var frames = new List<GifStep>();
        int firstEnd = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int marker = Byte();
            if (marker == 0x3b && frames.Count > 0)
                return new(width, height, repeat, frames, background, position, false);
            if (marker == 0x21)
            {
                switch (Byte())
                {
                    case 0xf9:
                        if (Byte() != 4)
                            throw new InvalidDataException();
                        int control = Byte();
                        transparent = (control & 1) != 0;
                        disposal = (control >> 2) & 7;
                        delay = Word() * 10;
                        Take(1);
                        if (Byte() != 0 || disposal > 3)
                            throw new InvalidDataException();
                        break;
                    case 0xff:
                        int length = Byte();
                        if (length != 11)
                            throw new InvalidDataException();
                        var app = data.AsSpan(Take(length), length);
                        if (app.SequenceEqual("NETSCAPE2.0"u8) || app.SequenceEqual("ANIMEXTS1.0"u8))
                        {
                            if (Byte() != 3 || Byte() != 1)
                                throw new InvalidDataException();
                            int times = Word();
                            repeat = times == 0 ? null : times;
                        }
                        Blocks();
                        break;
                    case 0xfe:
                        Blocks();
                        break;
                    default:
                        throw new InvalidDataException("Unsupported GIF extension.");
                }
                continue;
            }
            if (marker != 0x2c)
                throw new InvalidDataException("Invalid GIF block.");
            if (frames.Count > 0 && (frames.Count == MaxFrames ||
                pixels * (frames.Count + 1) + (data.Length + 3) / 4 > pixelBudget))
                return new(width, height, 0, [frames[0]], background, firstEnd, true);

            PixelRect region = new(Word(), Word(), Word(), Word());
            if (region.IsEmpty || region.Right > width || region.Bottom > height)
                throw new InvalidDataException("GIF frame outside canvas.");
            int descriptor = Byte();
            if ((descriptor & 128) != 0)
                Take(3 * (2 << (descriptor & 7)));
            if (Byte() is < 2 or > 8)
                throw new InvalidDataException();
            Blocks();
            frames.Add(new(region, delay, disposal, transparent));
            if (frames.Count == 1)
                firstEnd = position;
            delay = disposal = 0;
            transparent = false;
        }
    }
}
