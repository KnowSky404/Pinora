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
    // Keep exact anchor frames even for tolerant joins, bounded by one full output pixel budget.
    private readonly LinkedList<(CapturedFrame Frame, ulong[] Rows)> checkpoints = new();
    private readonly int undoLimit;
    private readonly int[] prefix;
    public int UndoCount => checkpoints.Count;
    public bool CanUndo => UndoCount > 0;
    public int Direction => direction;
    public int FixedTop => header.Length / previous.Stride;
    public int FixedBottom => footer.Length / previous.Stride;
    public bool Tolerant => tolerant;

    // Number of rows above the latest join in the composed image, including fixed rows.
    public int? LastJoinRow => Count < 2 ? null : direction > 0
        ? Height - FixedBottom - strips.Last!.Value.Length / previous.Stride
        : FixedTop + strips.First!.Value.Length / previous.Stride;

    public bool Undo()
    {
        if (checkpoints.Last is not { } last)
            return false;
        var state = last.Value;
        checkpoints.RemoveLast();
        var added = direction > 0 ? strips.Last! : strips.First!;
        Height -= added.Value.Length / previous.Stride;
        strips.Remove(added);
        previous = state.Frame;
        rows = state.Rows;
        if (Count == 1)
            direction = 0;
        return true;
    }

    // Sample strips directly so live updates never allocate a full composite.
    public CapturedFrame Thumbnail(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        double scale = Math.Min(1, Math.Min(144d / Width, 256d / Height));
        int w = Math.Max(1, (int)(Width * scale)), h = Math.Max(1, (int)(Height * scale));
        var pixels = new byte[w * h * 4];
        int first = 0, y = 0;
        void Sample(ReadOnlyMemory<byte> part)
        {
            int end = first + part.Length / previous.Stride;
            while (y < h && y * Height / h < end)
            {
                token.ThrowIfCancellationRequested();
                int row = (y * Height / h - first) * previous.Stride;
                for (int x = 0; x < w; x++)
                    part.Span.Slice(row + (x * Width / w) * 4, 4).CopyTo(pixels.AsSpan((y * w + x) * 4));
                y++;
            }
            first = end;
        }
        Sample(header);
        foreach (var strip in strips)
            Sample(strip);
        Sample(footer);
        return new CapturedFrame(new(0, 0, w, h), pixels);
    }

    private readonly ReadOnlyMemory<byte> header, footer;
    private readonly bool tolerant;
    private ReadOnlyMemory<byte> Body(CapturedFrame frame) =>
        frame.Pixels.Slice(header.Length, frame.Pixels.Length - header.Length - footer.Length);

    public int Width => previous.Bounds.Width;
    public int Height { get; private set; }
    public int Count => strips.Count;
    public bool CanAppend => Count < MaxFrames && CanStart(new(0, 0, Width, Height));

    public static bool Fits(PixelRect box) => box.Height >= 32 && box.Height <= MaxDimension &&
        box.Width is > 0 and <= MaxDimension && box.Area <= MaxPixels;

    public static bool CanStart(PixelRect box) => Fits(box) && Fits(box with { Height = box.Height + 1 });

    public ScrollStitcher(CapturedFrame first, CancellationToken token, int top = 0, int bottom = 0, bool tolerant = false)
    {
        if (!Fits(first.Bounds) || top < 0 || bottom < 0 || (long)top + bottom > first.Bounds.Height - 32)
            throw new ArgumentException("Invalid scrolling capture area.", nameof(first));

        undoLimit = (int)Math.Min(8, MaxPixels / first.Bounds.Area);
        this.tolerant = tolerant;
        header = first.Pixels[..(top * first.Stride)];
        footer = first.Pixels[(first.Pixels.Length - bottom * first.Stride)..];
        previous = first;
        Height = first.Bounds.Height;
        rows = HashRows(first, token);
        prefix = new int[rows.Length];
        strips.AddLast(Body(first));
    }

    public ScrollStep Append(CapturedFrame next, CancellationToken token, int expectedDirection = 0)
    {
        token.ThrowIfCancellationRequested();
        if (expectedDirection is < -1 or > 1)
            throw new ArgumentOutOfRangeException(nameof(expectedDirection));
        if (next.Bounds != previous.Bounds)
            throw new ArgumentException("Scrolling capture area changed.", nameof(next));
        if (!CanAppend)
            return ScrollStep.Limit;

        var before = Body(previous);
        var after = Body(next);
        // Most samples while paused or waiting for a wheel event have identical bytes.
        // Compare bounded blocks first so unchanged frames need neither hashing nor a new row array.
        if (EqualRgb(before.Span, after.Span, token)) return ScrollStep.Unchanged;
        var current = HashRows(next, token);
        if (rows.AsSpan().SequenceEqual(current)) return ScrollStep.Unmatched;

        int down = Overlap(rows, current), up = Overlap(current, rows);
        if (down < 0 || up < 0 || (down > 0 && up > 0))
            return ScrollStep.Unmatched;
        bool approximate = down == 0 && up == 0;
        if (approximate)
        {
            if (!tolerant)
                return ScrollStep.Unmatched;
            int shift = ScrollTolerance.Shift(before.Span, after.Span, Width, token);
            if (shift == 0)
                return ScrollStep.Unmatched;
            if (shift > 0)
                down = current.Length - shift;
            else
                up = current.Length + shift;
        }
        int sign = down > 0 ? 1 : -1;
        if ((direction != 0 && direction != sign) || (expectedDirection != 0 && expectedDirection != sign))
            return ScrollStep.Unmatched;
        int overlap = Math.Max(down, up);
        int added = current.Length - overlap;
        if (!Fits(new(0, 0, Width, Height + added)))
            return ScrollStep.Limit;
        int stride = next.Stride;
        var left = down > 0 ? before : after;
        var right = down > 0 ? after : before;
        if (!approximate && !EqualRgb(left.Span[(added * stride)..], right.Span[..(overlap * stride)], token))
            return ScrollStep.Unmatched;

        // Do not retain the entire backing frame for a small appended strip.
        var strip = after.Slice(down * stride, added * stride).ToArray();
        token.ThrowIfCancellationRequested();
        if (checkpoints.Count == undoLimit) checkpoints.RemoveFirst();
        checkpoints.AddLast((previous, rows));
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
        header.Span.CopyTo(pixels);
        int offset = header.Length;
        foreach (var strip in strips)
        {
            token.ThrowIfCancellationRequested();
            strip.Span.CopyTo(pixels.AsSpan(offset));
            offset += strip.Length;
        }
        footer.Span.CopyTo(pixels.AsSpan(offset));
        return new CapturedFrame(new(0, 0, Width, Height), pixels);
    }

    private ulong[] HashRows(CapturedFrame frame, CancellationToken token)
    {
        var body = Body(frame);
        var hashes = new ulong[body.Length / frame.Stride];
        var data = MemoryMarshal.Cast<byte, uint>(body.Span);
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
        const int block = 64 * 1024;
        for (int offset = 0; offset < a.Length; offset += block)
        {
            token.ThrowIfCancellationRequested();
            int length = Math.Min(block, a.Length - offset);
            var left = MemoryMarshal.Cast<byte, uint>(a.Slice(offset, length));
            var right = MemoryMarshal.Cast<byte, uint>(b.Slice(offset, length));
            if (left.SequenceEqual(right)) continue;
            // The reserved BGRX byte does not contribute to visible pixels.
            for (int i = 0; i < left.Length; i++)
                if (((left[i] ^ right[i]) & 0xffffff) != 0) return false;
        }
        return true;
    }

    // KMP prefix links enumerate all valid suffix lengths, including periodic content.
    // Return -1 for ambiguity, 0 for no sufficiently detailed match.
    private int Overlap(ulong[] left, ulong[] right)
    {
        int minimum = Math.Max(16, (right.Length + 3) / 4);
        var distinct = new HashSet<ulong>();
        int end = 0;
        while (end < right.Length && distinct.Count < 4)
            distinct.Add(right[end++]);
        if (distinct.Count < 4)
            return 0;
        minimum = Math.Max(minimum, end);
        prefix[0] = 0;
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
