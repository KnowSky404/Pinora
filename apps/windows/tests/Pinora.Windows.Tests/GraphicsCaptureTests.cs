using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class GraphicsCaptureTests(ITestOutputHelper log)
{
    [Fact]
    public async Task CancellationPrecedesDeviceCreationAndUnavailableCaptureIsExplicit()
    {
        var monitors = NativeDesktop.EnumerateMonitors();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GraphicsCapture.Freeze(monitors, new(true)));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var frames = await Task.Run(() => GraphicsCapture.Freeze(monitors, timeout.Token));
            Assert.Equal(monitors.Select(x => x.Bounds), frames.Select(x => x.Bounds));
            log.WriteLine("WGC returned all display frames. Pixel accuracy unverified.");
        }
        catch (InvalidOperationException error) when (error.InnerException is NotSupportedException or
            System.Runtime.InteropServices.COMException or UnauthorizedAccessException or OperationCanceledException)
        {
            Assert.Contains("Windows Graphics Capture unavailable", error.Message);
            log.WriteLine("WGC unavailable ({0}, {1:X8}). Verified error path only.",
                error.InnerException.GetType().Name, error.InnerException.HResult);
        }
    }
}
