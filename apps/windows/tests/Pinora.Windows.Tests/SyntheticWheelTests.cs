using System.Diagnostics;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class SyntheticWheelTests
{
    [Fact]
    public void ScrollOnlyTheVerifiedSyntheticWindow()
    {
        const string script = """
            Add-Type -AssemblyName System.Windows.Forms
            $form = New-Object System.Windows.Forms.Form
            $form.Width = 440
            $form.Height = 340
            $form.StartPosition = 'CenterScreen'
            $form.TopMost = $true
            $form.Text = 'Synthetic'
            $form.Add_MouseWheel({ param($sender,$e) $form.Text = [string]$e.Delta })
            [System.Windows.Forms.Application]::Run($form)
            """;
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Sta", "-Command", script })
            start.ArgumentList.Add(arg);
        using var fixture = Process.Start(start)!;
        try
        {
            bool Title(string value) => SpinWait.SpinUntil(() =>
            {
                fixture.Refresh();
                return fixture.MainWindowTitle == value;
            }, 10000);
            Assert.True(Title("Synthetic"));
            NativeDesktop.WaitForComposition();
            var hwnd = fixture.MainWindowHandle;
            var b = PinDesktop.Bounds(hwnd)!.Value;
            var point = new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2);
            var area = new PixelRect(point.X - 40, point.Y - 40, 80, 80);
            var target = ScrollTarget.Find(area);
            Assert.Equal(hwnd, target.Window);
            Assert.Equal((uint)fixture.Id, target.Process);
            Assert.True(target.Wheel(area, point, 1, default));
            Assert.True(Title("-120"));
            Assert.True(target.Wheel(area, point, -1, default));
            Assert.True(Title("120"));
            Assert.Throws<InvalidOperationException>(() => (target with { Process = 0 }).Wheel(area, point, 1, default));
            Assert.False(target.Wheel(area, new(area.Right, point.Y), 1, default));
            fixture.Refresh();
            Assert.Equal("120", fixture.MainWindowTitle);
        }
        finally
        {
            if (!fixture.HasExited) fixture.Kill();
        }
    }
}
