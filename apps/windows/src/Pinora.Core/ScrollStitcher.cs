using System.Runtime.InteropServices;

namespace Pinora.Core;

public enum ScrollStep { Added, Unchanged, Unmatched, Limit }

/// <summary>Only commit an unambiguous vertical shift with a verified overlap.</summary>
public sealed class ScrollStitcher
{
    private const int MaxDimension = 16384;
    private const int MaxPixels = 16_000_000;
    private const int MaxFrames = 128;
    private readonly LinkedList<ReadOnlyMemory<byte>> strips = new();
    private CapturedFrame previous;
    private ulong[] rows;
    private int direction;

    public int Width => previous.Bounds.Width;
    public int Height { get; private set; }
    public int Count => strips.Count;

    public static bool Fits(PixelRect box) => box.Height >= 32 && box.Height <= MaxDimension &&
        box.Width is > 0 and <= MaxDimension && box.Area <= MaxPixels;

    public ScrollStitcher(CapturedFrame first, CancellationToken token)
    {
        if (!Fits(first.Bounds))
            throw new ArgumentException("Invalid scrolling capture area.", nameof(first));

        previous = first;
        Height = first.Bounds.Height;
        rows = HashRows(first, token);
        strips.AddLast(first.Pixels);
    }

    public ScrollStep Append(CapturedFrame next, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (next.Bounds != previous.Bounds)
            throw new ArgumentException("Scrolling capture area changed.", nameof(next));
        if (Count >= MaxFrames)
            return ScrollStep.Limit;

        var current = HashRows(next, token);
        if (rows.AsSpan().SequenceEqual(current))
            return EqualRgb(previous.Pixels.Span, next.Pixels.Span, token) ? ScrollStep.Unchanged : ScrollStep.Unmatched;

        int down = Overlap(rows, current), up = Overlap(current, rows);
        if (down < 0 || up < 0 || (down == 0) == (up == 0))
            return ScrollStep.Unmatched;
        int sign = down > 0 ? 1 : -1;
        if (direction != 0 && direction != sign)
            return ScrollStep.Unmatched;

        int overlap = Math.Max(down, up);
        int added = current.Length - overlap;
        if (Height + added > MaxDimension || (long)(Height + added) * Width > MaxPixels)
            return ScrollStep.Limit;

        int stride = next.Stride;
        var left = down > 0 ? previous : next;
        var right = down > 0 ? next : previous;
        if (!EqualRgb(left.Pixels.Span[(added * stride)..], right.Pixels.Span[..(overlap * stride)], token))
            return ScrollStep.Unmatched;

        // Do not retain the entire backing frame for a small appended strip.
        var strip = next.Pixels.Slice(down * stride, added * stride).ToArray();
        token.ThrowIfCancellationRequested();
        if (down > 0)
            strips.AddLast(strip);
        else
            strips.AddFirst(strip);
        direction = sign;
        previous = next;
        rows = current;
        Height += added;
        return ScrollStep.Added;
    }

    public CapturedFrame Compose(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var pixels = new byte[Width * Height * 4];
        int offset = 0;
        foreach (var strip in strips)
        {
            token.ThrowIfCancellationRequested();
            strip.Span.CopyTo(pixels.AsSpan(offset));
            offset += strip.Length;
        }
        return new CapturedFrame(new(0, 0, Width, Height), pixels);
    }

    private static ulong[] HashRows(CapturedFrame frame, CancellationToken token)
    {
        var hashes = new ulong[frame.Bounds.Height];
        var data = MemoryMarshal.Cast<byte, uint>(frame.Pixels.Span);
        for (int y = 0; y < hashes.Length; y++)
        {
            token.ThrowIfCancellationRequested();
            ulong hash = 14695981039346656037;
            foreach (uint pixel in data.Slice(y * frame.Bounds.Width, frame.Bounds.Width))
                hash = unchecked((hash ^ (pixel & 0xffffff)) * 1099511628211);
            hashes[y] = hash;
        }
        return hashes;
    }

    private static bool EqualRgb(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, CancellationToken token)
    {
        var left = MemoryMarshal.Cast<byte, uint>(a);
        var right = MemoryMarshal.Cast<byte, uint>(b);
        for (int i = 0; i < left.Length; i++)
        {
            if ((i & 16383) == 0)
                token.ThrowIfCancellationRequested();
            if (((left[i] ^ right[i]) & 0xffffff) != 0)
                return false;
        }
        return true;
    }

    // KMP prefix links enumerate all valid suffix lengths, including periodic content.
    // Return -1 for ambiguity, 0 for no sufficiently detailed match.
    private static int Overlap(ulong[] left, ulong[] right)
    {
        int minimum = Math.Max(16, (right.Length + 3) / 4);
        var distinct = new HashSet<ulong>();
        int end = 0;
        while (end < right.Length && distinct.Count < 4)
            distinct.Add(right[end++]);
        if (distinct.Count < 4)
            return 0;
        minimum = Math.Max(minimum, end);
        var prefix = new int[right.Length];
        int Advance(int matched, ulong value)
        {
            while (matched > 0 && (matched == right.Length || right[matched] != value))
                matched = prefix[matched - 1];
            return right[matched] == value ? matched + 1 : matched;
        }

        for (int i = 1; i < right.Length; i++)
            prefix[i] = Advance(prefix[i - 1], right[i]);
        int longest = 0;
        foreach (var row in left)
            longest = Advance(longest, row);
        if (longest < minimum)
            return 0;
        return prefix[longest - 1] >= minimum ? -1 : longest;
    }
}
