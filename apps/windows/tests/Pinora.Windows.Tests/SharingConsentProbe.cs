using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class SharingConsentProbe
{
    [Theory]
    [InlineData("SaveProfile", "change")]
    [InlineData("DeleteProfile", "change")]
    [InlineData("SaveProfile", "cancel")]
    [InlineData("DeleteProfile", "cancel")]
    [InlineData("SaveProfile", "accept")]
    [InlineData("DeleteProfile", "accept")]
    public Task CheckRealDialog(string command, string scenario) => StaThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("PINORA_SHARE_DIALOG") != "1") return;
        var slots = new LoadSlots();
        string Encode(string path) => new ServiceProfile(ServiceKind.MicroBin,
            $"https://example.invalid/{path}/").Encode(ServiceKind.MicroBin);
        slots.Data[RemoteSlot.Upload] = Encode("old");
        var window = new UploadWindow(new Whiteboard(160, 100, false).Create(), slots)
            { Title = "Pinora isolated test " + Guid.NewGuid().ToString("N") };
        try
        {
            window.Show();
            window.Address.Text = "https://example.invalid/new/";
            var owner = new WindowInteropHelper(window).Handle;
            string title = window.Title;
            var button = window.Options.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
                .Single(b => AutomationProperties.GetAutomationId(b) == command);
            var response = Task.Run(async () =>
            {
                long start = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(8))
                {
                    await Task.Delay(10);
                    nint dialog = GetWindow(owner, 6);
                    if (dialog == 0 || dialog == owner || GetWindow(dialog, 4) != owner) continue;
                    if (GetWindowThreadProcessId(dialog, out int process) != GetWindowThreadProcessId(owner, out _) ||
                        process != Environment.ProcessId) continue;
                    var caption = new StringBuilder(128);
                    GetWindowText(dialog, caption, caption.Capacity);
                    if (caption.ToString() != title || GetDlgItem(dialog, 6) == 0 || GetDlgItem(dialog, 7) == 0) continue;
                    int id = scenario == "cancel" ? 7 : 6;
                    int reads;
                    lock (RemoteProxyStore.Gate)
                    {
                        reads = slots.Reads.Count;
                        if (scenario == "change") slots.Data[RemoteSlot.Upload] = Encode("other");
                    }
                    Assert.True(PostMessage(dialog, 0x0111, id, GetDlgItem(dialog, id)));
                    Assert.Equal(1, reads);
                    return;
                }
                Assert.Fail("Test window did not own a matching confirmation.");
            });
            var click = window.Dispatcher.InvokeAsync(() => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            long started = Stopwatch.GetTimestamp();
            while ((!click.Task.IsCompleted || !window.IsEnabled) && Stopwatch.GetElapsedTime(started).TotalSeconds < 12)
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            response.GetAwaiter().GetResult();
            Assert.True(window.IsEnabled);
            Assert.Equal(scenario == "accept" ? 1 : 0, slots.Writes.Count);
            Assert.Equal(scenario switch
            {
                "cancel" => Encode("old"),
                "change" => Encode("other"),
                _ => command == "SaveProfile" ? Encode("new") : null
            }, slots.Data[RemoteSlot.Upload]);
            Assert.All(slots.Reads, slot => Assert.Equal(RemoteSlot.Upload, slot));
        }
        finally { window.Close(); }
    });

    [DllImport("user32.dll")] private static extern nint GetWindow(nint owner, int command);
    [DllImport("user32.dll")] private static extern nint GetDlgItem(nint window, int button);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(nint window, int message, nint w, nint l);
}
