using System.Diagnostics;
using System.IO;
using Pinora.App;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ScrollWindowProbe(ITestOutputHelper log)
{
    private static Process Start(bool layered = false)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
            "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Sta");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add($$"""
            Add-Type -AssemblyName PresentationFramework
            $window = New-Object System.Windows.Window
            $window.Title = 'Pinora synthetic scroll target'
            $window.WindowStyle = 'None'
            $window.AllowsTransparency = ${{layered}}
            $window.Topmost = $true
            $window.WindowStartupLocation = 'CenterScreen'
            $window.Width = 400
            $window.Height = 240
            $window.Background = '{{(layered ? "#01000000" : "YellowGreen")}}'
            $timer = New-Object System.Windows.Threading.DispatcherTimer
            $timer.Interval = [TimeSpan]::FromSeconds(30)
            $timer.Add_Tick({ $timer.Stop(); $window.Close() })
            $timer.Start()
            $null = $window.ShowDialog()
            """);
        return Process.Start(start)!;
    }

    private static ScrollTarget WaitForWindow(Process process)
    {
        ScrollTarget found = default;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            found = ScrollTarget.CaptureStack().FirstOrDefault(t =>
                t.Process == process.Id && t.Bounds.Width >= 300 && t.Bounds.Height >= 180);
            return found.Window != 0;
        }, TimeSpan.FromSeconds(12)));
        NativeDesktop.WaitForComposition();
        return found;
    }

    [Fact]
    public async Task TwoSyntheticWindowsAtTheSameLocation()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        using var first = Start();
        var a = WaitForWindow(first);
        var area = new PixelRect(a.Bounds.X + 80, a.Bounds.Y + 80, 96, 64);
        var before = ScrollTarget.CaptureStack();
        var sample = DesktopCapture.Sample(a, area, default);
        var after = ScrollTarget.CaptureStack();
        Assert.Equal(a, ScrollTarget.FromFreeze(area, before, after));
        a.Verify(area);
        Assert.True(first.CloseMainWindow());
        Assert.True(first.WaitForExit(5000));
        using var second = Start();
        try
        {
            var b = WaitForWindow(second);
            Assert.Equal(a.Bounds, b.Bounds);
            Assert.True(a.SupportsScroll && b.SupportsScroll);
            Assert.NotEqual(a.Process, b.Process);
            Assert.Equal(b, ScrollTarget.Find(area));
            Assert.Null(ScrollTarget.FromFreeze(area, before, ScrollTarget.CaptureStack()));
            int reviews = 0;
            var capture = new ScrollCapture(_ => reviews++);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => capture.Run(sample, a, default));
            Assert.Equal(Ui.ScrollNeedsSameWindow, error.Message);
            Assert.Equal(0, reviews);
            log.WriteLine("Same bounds, distinct process. Old live Find chose B. Frozen A rejected B before the first review.");
            var times = new double[40];
            for (int i = -5; i < times.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                var stack = ScrollTarget.CaptureStack();
                if (i >= 0) times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.Contains(b, stack);
            }
            Array.Sort(times);
            log.WriteLine($"Extra stack scan n=40 median={(times[19] + times[20]) / 2:F3} ms p95={times[37]:F3} ms");
            using var overlay = Start(layered: true);
            try
            {
                var top = WaitForWindow(overlay);
                var covered = ScrollTarget.CaptureStack();
                Assert.Equal(top, covered.First(t => !t.Bounds.Intersect(area).IsEmpty));
                Assert.Equal(area, top.Bounds.Intersect(area));
                Assert.False(top.SupportsScroll);
                Assert.Contains(top, ScrollTarget.ForSelection(covered));
                Assert.Null(ScrollTarget.FromFreeze(area, covered, covered));
                Assert.Throws<InvalidOperationException>(() => ScrollTarget.Find(area));
                Assert.Throws<InvalidOperationException>(() => DesktopCapture.Sample(top, area, default));
                Assert.Throws<InvalidOperationException>(() => top.Wheel(area, new(area.X + 40, area.Y + 20), 1, default));
                await Assert.ThrowsAsync<InvalidOperationException>(() => capture.Run(sample, top, default));
                Assert.Equal(0, reviews);
                log.WriteLine("External layered top window remained selectable. Frozen, live, sample and wheel guards all refused it.");
            }
            finally { overlay.CloseMainWindow(); }
        }
        finally { second.CloseMainWindow(); }
    }
}
