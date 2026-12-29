using System.IO;
using System.Text;

namespace Pinora.Core;

/// <summary>VP8L literal stream (RFC 9649 section 3). Fixed byte codes bound output size even for noise.</summary>
public static class PreviousWebp
{
    public const int MaxDimension = 16384;

    private static readonly byte[] Reverse = Enumerable.Range(0, 256).Select(value =>
    {
        int reversed = 0;
        for (int i = 0; i < 8; i++)
            reversed |= ((value >> i) & 1) << (7 - i);
        return (byte)reversed;
    }).ToArray();

    public static void Write(Stream target, int width, int height, ReadOnlySpan<byte> bgra, CancellationToken token)
    {
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension ||
            bgra.Length != CapturedFrame.ByteCount(new(0, 0, width, height)) || !target.CanSeek)
            throw new InvalidDataException("Invalid WebP dimensions or target.");
        token.ThrowIfCancellationRequested();
        using var writer = new BinaryWriter(target, Encoding.ASCII, leaveOpen: true);
        long start = target.Position;
        writer.Write("RIFF"u8);
        writer.Write(0);
        writer.Write("WEBPVP8L"u8);
        writer.Write(0);
        writer.Write((byte)0x2f);
        writer.Write((uint)((width - 1) | ((height - 1) << 14) | (1 << 28)));

        var bits = new Bits(target);
        bits.Put(0, 3); // No transforms, cache, or spatially varying entropy codes.
        int[] order = [1, 2, 0, 3];
        var literals = new List<int>();
        foreach (int channel in order)
        {
            byte first = bgra[channel];
            int p = channel + 4;
            while (p < bgra.Length && bgra[p] == first)
            {
                if ((p & 65535) < 4)
                    token.ThrowIfCancellationRequested();
                p += 4;
            }
            if (p >= bgra.Length)
            {
                bits.Constant(first);
                continue;
            }
            literals.Add(channel);
            bits.Put(0, 1); // Normal Huffman code.
            bits.Put(8, 4); // Twelve code-length alphabet entries.
            for (int i = 0; i < 12; i++)
                bits.Put(i is 2 or 11 ? 1 : 0, 3); // Only symbols 0 and 8 have length one.
            bits.Put(0, 1); // Full alphabet.
            for (int i = 0; i < 32; i++)
                bits.Put(255, 8);
            if (channel == 1)
                bits.Put(0, 24); // Unused LZ77 length codes.
        }
        bits.Constant(0); // Distance tree.
        var channels = literals.ToArray();
        if (channels.Length > 0)
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                    foreach (int channel in channels)
                        bits.Put(Reverse[bgra[(y * width + x) * 4 + channel]], 8);
            }
        bits.Finish();
        int size = checked((int)(target.Position - start - 20));
        if ((size & 1) != 0)
            writer.Write((byte)0);
        long end = target.Position;
        target.Position = start + 4;
        writer.Write(checked((int)(end - start - 8)));
        target.Position = start + 16;
        writer.Write(size);
        target.Position = end;
    }

    private sealed class Bits(Stream stream)
    {
        private readonly byte[] buffer = new byte[65536];
        private int used, count;
        private uint word;

        public void Constant(byte value)
        {
            Put(5, 3); // Simple tree, one symbol, eight-bit symbol value.
            Put(value, 8);
        }

        public void Put(int value, int length)
        {
            word |= (uint)value << count;
            count += length;
            while (count >= 8)
            {
                buffer[used++] = (byte)word;
                word >>= 8;
                count -= 8;
                if (used == buffer.Length)
                {
                    stream.Write(buffer);
                    used = 0;
                }
            }
        }

        public void Finish()
        {
            if (count > 0)
                Put(0, 8 - count);
            stream.Write(buffer.AsSpan(0, used));
        }
    }
}
