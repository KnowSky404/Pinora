using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class StaResourceProbe(ITestOutputHelper log)
{
    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint kind);

    [Fact]
    public async Task SampleOwnedDispatchers()
    {
        string? mode = Environment.GetEnvironmentVariable("PINORA_STA_TRIAL");
        if (mode == null) return;
        using var process = Process.GetCurrentProcess();
        var dispatchers = new List<WeakReference>();
        var windows = new List<WeakReference>();
        var timer = Stopwatch.StartNew();
        for (int round = 1; round <= 65; round++)
        {
            await StaThread.Run(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatchers.Add(new(dispatcher));
                var pins = new PinWindows();
                try
                {
                    var pin = pins.Add(new Whiteboard(320, 180, false).Create(), NativeDesktop.CursorPosition());
                    windows.Add(new(pin));
                    dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                }
                finally
                {
                    pins.CloseAll();
                    if (mode == "shutdown") dispatcher.InvokeShutdown();
                }
            });
            if ((round - 5) % 15 == 0) Report(round, false);
        }
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Report(65, true);

        void Report(int round, bool collected)
        {
            process.Refresh();
            log.WriteLine($"STA {mode} round={round} GC={collected} handles={process.HandleCount} GDI={GetGuiResources(process.Handle, 0)} USER={GetGuiResources(process.Handle, 1)} private={process.PrivateMemorySize64 / 1048576d:F1} MiB dispatchers={dispatchers.Count(r => r.IsAlive)} windows={windows.Count(r => r.IsAlive)} elapsed={timer.ElapsedMilliseconds} ms");
        }
    }
}
