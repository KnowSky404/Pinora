using System.Runtime.InteropServices;
using System.Text;

namespace Pinora.Core;

/// <summary>VP8L literal stream (RFC 9649 section 3). Fixed byte codes bound output size even for noise.</summary>
public static class WebpLossless
{
    public const int MaxDimension = 16384;

    private static readonly byte[] Reverse = Enumerable.Range(0, 256).Select(value =>
    {
        int reversed = 0;
        for (int i = 0; i < 8; i++)
            reversed |= ((value >> i) & 1) << (7 - i);
        return (byte)reversed;
    }).ToArray();

    public static void Write(Stream target, int width, int height, ReadOnlySpan<byte> bgra, CancellationToken token) =>
        Encode(target, width, height, bgra, token, null);

    /// <summary>Read tightly packed BGRA rows from a stable source, at most twice per row.</summary>
    public static void WriteRows(Stream target, int width, int height, CancellationToken token,
        Action<int, int, byte[]> readRows) =>
        Encode(target, width, height, default, token, readRows ?? throw new ArgumentNullException(nameof(readRows)));

    private static void Encode(Stream target, int width, int height, ReadOnlySpan<byte> bgra, CancellationToken token,
        Action<int, int, byte[]>? readRows)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension)
            throw new InvalidDataException("Invalid WebP dimensions or target.");
        int length = CapturedFrame.ByteCount(new(0, 0, width, height));
        if (!target.CanSeek || (readRows == null && bgra.Length != length))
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

        const int stripBytes = 1024 * 1024;
        int stride = width * 4;
        int rows = readRows == null ? height : Math.Min(height, stripBytes / stride);
        byte[] buffer = readRows == null ? [] : new byte[rows * stride];
        int loaded = -1;
        ReadOnlySpan<byte> Read(int y, ReadOnlySpan<byte> full)
        {
            token.ThrowIfCancellationRequested();
            if (readRows == null) return full;
            int count = Math.Min(rows, height - y);
            if (loaded != y)
            {
                readRows(y, count, buffer);
                token.ThrowIfCancellationRequested();
                loaded = y;
            }
            return buffer.AsSpan(0, count * stride);
        }

        // A varying channel needs a literal tree. Once known, skip it in later strips.
        Span<int> constants = stackalloc int[4];
        for (int y = 0; y < height; y += rows)
        {
            var pixels = Read(y, bgra);
            // Compare a uniform strip with the previous strips just once.
            var colors = MemoryMarshal.Cast<byte, uint>(pixels);
            if (readRows != null && !colors.ContainsAnyExcept(colors[0])) pixels = pixels[..4];
            for (int channel = 0; channel < 4; channel++)
            {
                int first = y == 0 ? pixels[channel] : constants[channel];
                if (first < 0) continue;
                int p = channel;
                while (p < pixels.Length && pixels[p] == first)
                {
                    if ((p & 65535) < 4) token.ThrowIfCancellationRequested();
                    p += 4;
                }
                constants[channel] = p < pixels.Length ? -1 : first;
            }
            if (!constants.ContainsAnyExcept(-1)) break;
        }

        var bits = new Bits(target);
        bits.Put(0, 3); // No transforms, cache, or spatially varying entropy codes.
        int[] order = [1, 2, 0, 3];
        var literals = new List<int>();
        foreach (int channel in order)
        {
            if (constants[channel] >= 0)
            {
                bits.Constant((byte)constants[channel]);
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
        for (int y = 0; channels.Length > 0 && y < height; y += rows)
        {
            var pixels = Read(y, bgra);
            for (int row = 0; row < pixels.Length; row += stride)
            {
                token.ThrowIfCancellationRequested();
                bits.WriteRow(pixels.Slice(row, stride), channels);
            }
        }
        bits.Finish();
        token.ThrowIfCancellationRequested();
        int size = checked((int)(target.Position - start - 20));
        if ((size & 1) != 0)
            writer.Write((byte)0);
        long end = target.Position;
        target.Position = start + 4;
        writer.Write(checked((int)(end - start - 8)));
        target.Position = start + 16;
        writer.Write(size);
        target.Position = end;
        token.ThrowIfCancellationRequested();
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

        public void WriteRow(ReadOnlySpan<byte> row, int[] channels)
        {
            // Each literal emits one byte, preserving the header's bit offset.
            uint carry = word;
            int shift = count, next = used;
            for (int p = 0; p < row.Length; p += 4)
            foreach (int channel in channels)
            {
                carry |= (uint)Reverse[row[p + channel]] << shift;
                Emit(ref next, (byte)carry);
                carry >>= 8;
            }
            word = carry;
            used = next;
        }

        public void Put(int value, int length)
        {
            word |= (uint)value << count;
            count += length;
            while (count >= 8)
            {
                Emit(ref used, (byte)word);
                word >>= 8;
                count -= 8;
            }
        }

        private void Emit(ref int index, byte value)
        {
            buffer[index++] = value;
            if (index == buffer.Length)
            {
                stream.Write(buffer);
                index = 0;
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
