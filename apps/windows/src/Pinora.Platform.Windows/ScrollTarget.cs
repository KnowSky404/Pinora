using System.Runtime.InteropServices;
using Pinora.Core;

namespace Pinora.Platform.Windows;

public readonly record struct ScrollTarget(nint Window, uint Process, PixelRect Bounds, bool SupportsScroll = true)
{
    public static ScrollTarget Find(PixelRect area)
    {
        if (!ScrollStitcher.Fits(area) ||
            NativeDesktop.EnumerateMonitors().Count(m => m.Bounds.Intersect(area) == area) != 1)
            throw new InvalidOperationException("Select at least 32 rows on one display, up to 16 MP and 16384 px per side.");

        return FirstCover(area, Visible()) ??
            throw new InvalidOperationException("Select a region fully inside one unobstructed application window.");
    }

    public static ScrollTarget? FromFreeze(PixelRect area, ScrollTarget[] before, ScrollTarget[] after) =>
        FirstCover(area, before) is { } target && target == FirstCover(area, after) ? target : null;

    private static ScrollTarget? FirstCover(PixelRect area, IEnumerable<ScrollTarget> stack)
    {
        foreach (var target in stack)
        {
            var overlap = area.Intersect(target.Bounds);
            if (overlap.IsEmpty)
                continue;
            // Never look through a partial obstruction, our own window or an unknown owner.
            return overlap == area && target.SupportsScroll && target.Window != 0 && target.Process != 0 &&
                target.Process != Environment.ProcessId ? target : null;
        }
        return null;
    }

    public bool Unchanged()
    {
        var hwnd = Window;
        return Visible().FirstOrDefault(t => t.Window == hwnd) == this;
    }

    public static ScrollTarget[] CaptureStack()
    {
        // Window enumeration is optional for an ordinary capture.
        try { return Visible().ToArray(); }
        catch (Exception) { return []; }
    }

    // Keep settings in its native Z position for selection only.
    public static ScrollTarget[] ForSelection(ScrollTarget[] stack, nint settingsWindow = 0) =>
        stack.Where(t => t.Window != 0 && t.Process != 0 &&
            (t.Process != Environment.ProcessId || t.Window == settingsWindow)).ToArray();

    private static IEnumerable<ScrollTarget> Visible()
    {
        nint handle = GetTopWindow(0);
        for (int i = 0; handle != 0 && i < 4096; i++, handle = GetWindow(handle, 2))
        {
            if (!IsWindowVisible(handle) || IsIconic(handle))
                continue;
            if (ReadCloaked(handle, 14, out int cloaked, sizeof(int)) >= 0 && cloaked != 0)
                continue;
            if (ReadBounds(handle, 9, out WindowRect rect, Marshal.SizeOf<WindowRect>()) < 0 &&
                !GetWindowRect(handle, out rect))
                yield break;
            var bounds = PixelRect.FromEdges(rect.Left, rect.Top, rect.Right, rect.Bottom);
            yield return new(handle, GetWindowThreadProcessId(handle, out uint pid) == 0 ? 0 : pid,
                bounds, SupportsSampling(handle));
        }
    }

    private static bool SupportsSampling(nint window)
    {
        // A stable overlay can otherwise hide a switch between two windows underneath it.
        if (!PinDesktop.HasStandardSurface(window) ||
            (GetWindowDisplayAffinity(window, out uint affinity) && affinity != 0))
            return false;
        int region = GetWindowRgnBox(window, out var box);
        if (region == 0) return true; // No explicit region is the normal case.
        const int simpleRectangle = 2;
        return region == simpleRectangle && GetWindowRect(window, out var outer) &&
            box.Left == 0 && box.Top == 0 && box.Right == outer.Right - outer.Left && box.Bottom == outer.Bottom - outer.Top;
    }

    public void Verify(PixelRect area)
    {
        if (Find(area) != this)
            throw new InvalidOperationException("The target changed. Start a new scroll capture.");
    }

    // Target a verified child at the scrolling body's center, without moving
    // the system pointer or injecting input into the foreground application.
    public bool Wheel(PixelRect area, PixelPoint point, int direction, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Verify(area);
        if (!area.Contains(point) || direction is not (-1 or 1) ||
            point.X is < short.MinValue or > short.MaxValue || point.Y is < short.MinValue or > short.MaxValue ||
            (GetAsyncKeyState(0x11) & 0x8000) != 0 || (GetAsyncKeyState(0x10) & 0x8000) != 0 ||
            (GetAsyncKeyState(0x12) & 0x8000) != 0)
            return false;
        var child = WindowFromPoint(new NativePoint { X = point.X, Y = point.Y });
        if (child == 0 || GetAncestor(child, 2) != Window ||
            GetWindowThreadProcessId(child, out uint pid) == 0 || pid != Process)
            return false;
        token.ThrowIfCancellationRequested();
        int coords = (point.Y << 16) | (ushort)point.X;
        return SendMessageTimeoutW(child, 0x020A, (nuint)(uint)(-120 * direction << 16),
            coords, 0x0002 | 0x0020, 200, out _) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nuint wp, nint lp,
        uint flags, uint timeout, out nuint result);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern nint GetTopWindow(nint parent);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out WindowRect rect);
    [DllImport("user32.dll")]
    private static extern int GetWindowRgnBox(nint window, out WindowRect rect);
    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int ReadCloaked(nint window, uint attribute, out int value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int ReadBounds(nint window, uint attribute, out WindowRect value, int size);
}
