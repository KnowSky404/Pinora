using System.Diagnostics;
using System.Diagnostics.Tracing;
using Pinora.Platform.Windows;

namespace Pinora.App;

[EventSource(Name = ShellIdentity.EventSourceName)]
internal sealed class CaptureMetrics : EventSource
{
    public static readonly CaptureMetrics Log = new();

    [NonEvent] public static double Elapsed(long since) => Stopwatch.GetElapsedTime(since).TotalMilliseconds;
    [Event(1)] public void AppReady(double milliseconds) => WriteEvent(1, milliseconds);
    [Event(2)] public void DesktopFrozen(double milliseconds, int displays) => WriteEvent(2, milliseconds, displays);
    [Event(3)] public void OverlayReady(double milliseconds) => WriteEvent(3, milliseconds);
    [Event(4)] public void SelectionReady(double milliseconds) => WriteEvent(4, milliseconds);
    [Event(5)] public void CopyCompleted(double milliseconds) => WriteEvent(5, milliseconds);
    [Event(6)] public void SaveCompleted(double milliseconds) => WriteEvent(6, milliseconds);
    [Event(7)] public void PinCreated(double milliseconds) => WriteEvent(7, milliseconds);
    [Event(8)] public void OperationFailed(int hresult) => WriteEvent(8, hresult);
}
