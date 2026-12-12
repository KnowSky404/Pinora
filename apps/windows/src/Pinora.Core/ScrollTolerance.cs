using System.Runtime.InteropServices;

namespace Pinora.Core;

/// <summary>Vote with unique horizontal bands, then verify every pixel in the aligned region.</summary>
internal static class ScrollTolerance
{
    public static int Shift(ReadOnlySpan<byte> previous, ReadOnlySpan<byte> next, int width, CancellationToken token)
    {
        int height = previous.Length / 4 / width;
        int minimum = Math.Max(16, (height + 3) / 4);
        int parts = Math.Min(4, width);
        var votes = new Dictionary<int, int>();
        for (int part = 0; part < parts; part++)
        {
            var left = Anchors(previous, width, part, parts, token);
            var right = Anchors(next, width, part, parts, token);
            foreach (var (hash, row) in left)
            {
                if (row < 0 || !right.TryGetValue(hash, out int other) || other < 0)
                    continue;
                int shift = row - other;
                if (height - Math.Abs(shift) >= minimum)
                    votes[shift] = 1 + votes.GetValueOrDefault(shift);
            }
        }
        int best = 0, count = 0, runner = 0;
        foreach (var (delta, hits) in votes)
            if (hits > count)
                (runner, count, best) = (count, hits, delta);
            else
                runner = Math.Max(runner, hits);
        if (best == 0 || count < 4 * parts || runner * 3 >= count)
            return 0;
        int offset = Math.Abs(best) * width;
        var a = MemoryMarshal.Cast<byte, uint>(previous);
        var b = MemoryMarshal.Cast<byte, uint>(next);
        if (best > 0)
            a = a[offset..];
        else
            b = b[offset..];
        int length = Math.Min(a.Length, b.Length);
        int different = 0;
        for (int i = 0; i < length; i++)
        {
            if ((i & 16383) == 0)
                token.ThrowIfCancellationRequested();
            if (((a[i] ^ b[i]) & 0xffffff) != 0 && ++different > length / 50)
                return 0;
        }
        return best;
    }

    private static Dictionary<ulong, int> Anchors(ReadOnlySpan<byte> pixels, int width, int part, int parts, CancellationToken token)
    {
        int start = width * part / parts, end = width * (part + 1) / parts;
        var data = MemoryMarshal.Cast<byte, uint>(pixels);
        Dictionary<ulong, int> unique = [];
        for (int y = 0; y < data.Length / width; y++)
        {
            token.ThrowIfCancellationRequested();
            ulong hash = 14695981039346656037;
            for (int x = start; x < end; x++)
                hash = unchecked((hash ^ (data[y * width + x] & 0xffffff)) * 1099511628211);
            if (!unique.TryAdd(hash, y))
                unique[hash] = -1;
        }
        return unique;
    }
}
