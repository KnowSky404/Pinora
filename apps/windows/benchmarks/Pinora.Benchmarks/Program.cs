using System.Diagnostics;
using System.Runtime.InteropServices;
using Pinora.Core;

Console.WriteLine($"{RuntimeInformation.OSDescription}; {RuntimeInformation.FrameworkDescription}; {RuntimeInformation.ProcessArchitecture}");
Run("1080p full display", [Create(new(0, 0, 1920, 1080))], new(0, 0, 1920, 1080));
Run("1080p partial crop", [Create(new(0, 0, 1920, 1080))], new(160, 90, 1600, 900));
Run("two 4K displays", [Create(new(-3840, 0, 3840, 2160)), Create(new(0, 0, 3840, 2160))],
    new(-3840, 0, 7680, 2160));

static CapturedFrame Create(PixelRect bounds)
{
    byte[] pixels = new byte[CapturedFrame.ByteCount(bounds)];
    new Random(42).NextBytes(pixels);
    return new CapturedFrame(bounds, pixels);
}

static void Run(string label, CapturedFrame[] frames, PixelRect selection)
{
    double[] times = new double[40];
    for (int i = 0; i < 5; i++)
        _ = FrameCrop.Compose(frames, selection);

    long bytes = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < times.Length; i++)
    {
        long started = Stopwatch.GetTimestamp();
        CapturedFrame frame = FrameCrop.Compose(frames, selection);
        times[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        GC.KeepAlive(frame);
    }

    long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
    Array.Sort(times);
    double median = (times[times.Length / 2 - 1] + times[times.Length / 2]) / 2;
    Console.WriteLine(FormattableString.Invariant(
        $"{label}: {times.Length} samples, median {median:0.00} ms, p95 {times[(int)Math.Ceiling(times.Length * .95) - 1]:0.00} ms, {allocated / times.Length:N0} B/op"));
}

static void ScrollIdle()
{
    var first = Create(new(0,0,1920,1080));
    var next = new CapturedFrame(first.Bounds, first.Pixels.ToArray());
    var stitcher = new ScrollStitcher(first, default);
    var times = new double[80];
    for (int i = 0; i < 10; i++) stitcher.Append(next, default);
    long start = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < times.Length; i++)
    {
        long t = Stopwatch.GetTimestamp();
        if (stitcher.Append(next, default) != ScrollStep.Unchanged) throw new InvalidOperationException();
        times[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    }
    long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
    Array.Sort(times);
    Console.WriteLine($"1080p idle scroll median {times[40]:F3} ms, {allocated / times.Length} B/frame");
}
ScrollIdle();
