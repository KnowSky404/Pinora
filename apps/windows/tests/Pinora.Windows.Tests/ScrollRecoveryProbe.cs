using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ScrollRecoveryProbe(ITestOutputHelper log)
{
    private static Process Start()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
            "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Sta", "-Command" })
            start.ArgumentList.Add(arg);
        start.ArgumentList.Add("""
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName System.Windows.Forms
            Add-Type -AssemblyName System.Drawing
            $form = New-Object System.Windows.Forms.Form
            $form.FormBorderStyle = 'None'
            $form.TopMost = $true
            $form.ClientSize = [Drawing.Size]::new(400, 240)
            $form.StartPosition = 'CenterScreen'
            $form.Add_Paint({
                param($sender, $eventArgs)
                $r = $sender.ClientRectangle
                $b = [Drawing.Drawing2D.LinearGradientBrush]::new($r, [Drawing.Color]::Blue, [Drawing.Color]::Yellow, [Drawing.Drawing2D.LinearGradientMode]::Vertical)
                $eventArgs.Graphics.FillRectangle($b, $r)
                $b.Dispose()
                [Console]::Out.WriteLine('paint')
            })
            $form.Add_MouseWheel({ [Console]::Out.WriteLine('wheel') })
            $timer = New-Object System.Windows.Forms.Timer
            $timer.Interval = 30000
            $timer.Add_Tick({ $timer.Stop(); $form.Close() })
            $timer.Start()
            [Windows.Forms.Application]::Run($form)
            """);
        return Process.Start(start)!;
    }

    private static ScrollTarget WaitForWindow(Process process)
    {
        ScrollTarget found = default;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            process.Refresh();
            if (process.HasExited) throw new InvalidOperationException("Synthetic window exited.");
            found = ScrollTarget.CaptureStack().FirstOrDefault(t => t.Process == process.Id &&
                t.Bounds.Width >= 240 && t.Bounds.Height >= 180);
            return found.Window != 0;
        }, TimeSpan.FromSeconds(12)));
        NativeDesktop.WaitForComposition();
        return found;
    }

    private static BitmapSource? Run(ScrollCapture capture, CapturedFrame first, ScrollTarget target)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var task = dispatcher.InvokeAsync<Task<BitmapSource?>>(() => capture.Run(first, target, timeout.Token)).Task.Unwrap();
        while (!task.IsCompleted && !timeout.IsCancellationRequested)
            dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint parameter, nint data);

    [Fact]
    public Task LayoutChangeKeepsTheAlreadyJoinedPixelsOnly() => StaThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        using var process = Start();
        int painted = 0, wheels = 0;
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == "paint") Interlocked.Increment(ref painted);
            if (e.Data == "wheel") Interlocked.Increment(ref wheels);
        };
        process.BeginOutputReadLine();
        try
        {
            var target = WaitForWindow(process);
            log.WriteLine("Dedicated target is visible.");
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref painted) > 0, TimeSpan.FromSeconds(5)));
            NativeDesktop.WaitForComposition();
            log.WriteLine("Dedicated target painted its gradient.");
            PixelRect area = new(target.Bounds.X + 75, target.Bounds.Y + 75, 96, 64);
            var source = DesktopCapture.Sample(target, area with { Y = area.Y - 8 }, default);
            var first = new CapturedFrame(area, source.Pixels.ToArray());
            var expected = DesktopCapture.Sample(target, area with { Y = area.Y - 5, Height = 67 }, default);
            var controller = new CaptureController(new PinWindows(), (_, error) => throw error);
            var capture = controller.BeginScrolling();
            using var messages = new HotkeyWindow(() => { }, controller.LayoutChanged, null);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            var started = Stopwatch.StartNew();
            Exception? failure = null;
            int reviews = 0;
            timer.Tick += (_, _) =>
            {
                try
                {
                    Assert.True(started.Elapsed < TimeSpan.FromSeconds(9));
                    var review = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
                        .Where(s => s.Dispatcher == timer.Dispatcher)
                        .Select(s => s.RootVisual).OfType<ScrollReview>().FirstOrDefault(r => r.IsVisible);
                    if (review == null)
                    {
                        if (reviews == 1 && started.ElapsedMilliseconds >= 1800) controller.PauseScroll();
                        return;
                    }
                    var panel = (DockPanel)review.Content;
                    var panes = panel.Children.OfType<WrapPanel>().ToArray();
                    var buttons = panes.First().Children.OfType<Button>().ToArray();
                    if (++reviews == 1)
                    {
                        log.WriteLine("Starting manual capture.");
                        started.Restart();
                        buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        return;
                    }
                    Assert.Equal(2, reviews);
                    Assert.True(buttons[2].IsEnabled);
                    var boxes = panes.SelectMany(p => p.Children.OfType<TextBox>()).ToArray();
                    boxes[0].Text = "3";
                    boxes[1].Text = "2";
                    timer.Stop();
                    SendMessage(messages.Handle, NativeDesktop.DisplayChangeMessage, 0, 0);
                    SendMessage(messages.Handle, NativeDesktop.SettingChangeMessage, 0x2f, 0);
                    review.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Assert.True(review.IsVisible && capture.LayoutInvalidated);
                    Assert.False(buttons[0].IsEnabled);
                    Assert.False(buttons[1].IsEnabled);
                    Assert.True(buttons[2].IsEnabled);
                    buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.True(review.IsVisible && !review.Resume);
                    buttons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception e)
                {
                    failure = e;
                    timer.Stop();
                    controller.Cancel();
                }
            };
            timer.Start();
            BitmapSource? result;
            try { result = Run(capture, first, target); }
            finally { timer.Stop(); }
            Assert.Null(failure);
            Assert.Equal(2, reviews);
            Assert.NotNull(result);
            Assert.True(result.IsFrozen);
            Assert.Equal((96, 67), (result.PixelWidth, result.PixelHeight));
            var bytes = new byte[expected.Pixels.Length];
            result.CopyPixels(bytes, 96 * 4, 0);
            int mismatch = 0;
            for (int i = 0; i < bytes.Length; i++)
                if ((i % 4) != 3 && bytes[i] != expected.Pixels.Span[i]) mismatch++;
            Assert.Equal(0, mismatch);
            Assert.Equal(0, Volatile.Read(ref wheels));
            log.WriteLine("Two 96x64 views joined to 96x72. Display and work-area invalidated. 3+2 trim retained, 96x67 RGB matched, zero wheels.");
        }
        finally { if (!process.HasExited) process.CloseMainWindow(); }
    });
}
