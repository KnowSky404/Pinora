using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinStackProbe(ITestOutputHelper log)
{
    [Theory]
    [InlineData(0)]
    [InlineData(64)]
    public Task CompareOrdering(int additional) => StaThread.Run(() =>
    {
        var windows = new List<Window>();
        var pins = new PinWindows();
        var open = new List<PinWindow>();
        Window[] Baseline()
        {
            var stack = PinDesktop.Stack();
            var sorted = open.OrderByDescending(pin => stack.GetValueOrDefault(new WindowInteropHelper(pin).Handle, int.MaxValue))
                .Cast<Window>().ToArray();
            return sorted.Where(pin => pin.IsVisible).ToArray();
        }
        try
        {
            for (int i = 0; i < additional; i++)
            {
                var window = new Window
                {
                    Width = 20, Height = 20, ShowActivated = false, ShowInTaskbar = false,
                    Opacity = 0, WindowStyle = WindowStyle.None
                };
                windows.Add(window);
                window.Show();
            }
            foreach (var count in new[] { 0, 1 })
            {
                if (count > 0)
                {
                    var pin = pins.Add(FrameBitmap.Create(new(new(0, 0, 20, 20), new byte[1600])), NativeDesktop.CursorPosition());
                    pin.Hide();
                    open.Add(pin);
                }
                var before = new double[40];
                var after = new double[40];
                long oldBytes = 0, newBytes = 0;
                const int batch = 32;
                for (int i = -5; i < 40; i++)
                for (int pass = 0; pass < 2; pass++)
                {
                    bool original = ((i + pass) & 1) == 0;
                    Func<Window[]> run = original ? Baseline : pins.HideForCapture;
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    long t = Stopwatch.GetTimestamp();
                    int hidden = 0;
                    for (int sample = 0; sample < batch; sample++) hidden += run().Length;
                    double elapsed = Stopwatch.GetElapsedTime(t).TotalMicroseconds / batch;
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                    Assert.Equal(0, hidden);
                    if (i < 0) continue;
                    (original ? before : after)[i] = elapsed;
                    if (original) oldBytes += bytes; else newBytes += bytes;
                }
                Array.Sort(before);
                Array.Sort(after);
                log.WriteLine($"Stack comparison additional={additional}, hidden={count}, 40x32, median us {before[19]:F3} -> {after[19]:F3}, P95 us {before[37]:F3} -> {after[37]:F3}, bytes {oldBytes / 1280} -> {newBytes / 1280}");
            }
        }
        finally
        {
            pins.CloseAll();
            foreach (var window in windows) window.Close();
        }
    });
}
