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
