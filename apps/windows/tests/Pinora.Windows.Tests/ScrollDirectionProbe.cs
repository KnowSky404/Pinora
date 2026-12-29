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
public sealed class ScrollDirectionProbe(ITestOutputHelper log)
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

    [Fact]
    public Task OppositeMovementPausesBeforeTheFirstWheel() => StaThread.Run(() =>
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
            foreach (int auto in new[] { 1, -1 })
            {
                // Two views of the same gradient shifted vertically by eight physical pixels.
                var source = DesktopCapture.Sample(target, area with { Y = area.Y + 8 * auto }, default);
                var first = new CapturedFrame(area, source.Pixels.ToArray());
                var control = new ScrollStitcher(first, default);
                Assert.Equal(ScrollStep.Added, control.Append(DesktopCapture.Sample(target, area, default), default));
                Assert.Equal(-auto, control.Direction);
                int reviews = 0;
                var capture = new ScrollCapture(window =>
                {
                    var review = Assert.IsType<ScrollReview>(window);
                    var panel = (DockPanel)review.Content;
                    var controls = panel.Children.OfType<WrapPanel>().First();
                    var buttons = controls.Children.OfType<Button>().ToArray();
                    var check = review.Dispatcher.InvokeAsync(() =>
                    {
                        try
                        {
                            if (++reviews == 1)
                            {
                                controls.Children.OfType<ComboBox>().Single().SelectedIndex = auto == 1 ? 1 : 2;
                                buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                return;
                            }
                            Assert.Equal(2, reviews);
                            Assert.False(buttons[2].IsEnabled);
                            Assert.Contains(Ui.NoMatchingScrollDirection, panel.Children.OfType<TextBlock>().First().Text);
                        }
                        finally { if (review.IsVisible) review.Close(); }
                    }, DispatcherPriority.ApplicationIdle);
                    review.ShowDialog();
                    check.Task.GetAwaiter().GetResult();
                });
                Assert.Null(Run(capture, first, target));
                Assert.Equal(2, reviews);
                Assert.Equal(0, Volatile.Read(ref wheels));
                log.WriteLine($"Auto {auto}, opposite valid join {control.Direction}: no join accepted, no wheel before review.");
            }
            NativeDesktop.WaitForComposition();
            Assert.True(target.Wheel(area, new(area.X + 40, area.Y + 20), 1, default));
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref wheels) == 1, TimeSpan.FromSeconds(3)));
            log.WriteLine("Positive control: test target received a verified wheel message.");
        }
        finally { if (!process.HasExited) process.CloseMainWindow(); }
    });
}
