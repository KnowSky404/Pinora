using System.ComponentModel;
using System.Runtime.InteropServices;
using Pinora.Core;

namespace Pinora.Platform.Windows;

public static class PinDesktop
{
    private const int Extended = -20;
    private const long Layered = 0x80000, Transparent = 0x20;
    public static bool Through(nint handle) => (GetWindowLongPtr(handle, Extended) & Transparent) != 0;

    public static void PassClicks(nint handle, bool enable, double opacity)
    {
        long before = GetWindowLongPtr(handle, Extended);
        if (before == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception();
        long next = enable ? before | Transparent | Layered : before & ~Transparent;
        if (!enable && opacity >= 1)
            next &= ~Layered;
        if (SetWindowLongPtr(handle, Extended, (nint)next) == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception();
        if (enable && !SetLayeredWindowAttributes(handle, 0, (byte)Math.Round(255 * opacity), 2))
        {
            int error = Marshal.GetLastPInvokeError();
            SetWindowLongPtr(handle, Extended, (nint)before);
            throw new Win32Exception(error);
        }
    }

    public static Dictionary<nint, int> Stack()
    {
        var order = new Dictionary<nint, int>();
        nint current = GetTopWindow(0);
        while (current != 0 && order.Count < 4096 && order.TryAdd(current, order.Count))
            current = GetWindow(current, 2);
        return order;
    }

    public static PixelRect? Bounds(nint hwnd) => GetWindowRect(hwnd, out var r) ? r.Bounds : null;

    public static void Magnet(nint pointer, IEnumerable<PixelRect> others, int distance)
    {
        var r = Marshal.PtrToStructure<Rect>(pointer);
        var box = r.Bounds;
        var screen = NativeDesktop.EnumerateMonitors().MaxBy(m => m.Bounds.Intersect(box).Area).WorkArea;
        var snapped = PinSnap.Align(box, screen, others, distance);
        r.Left = snapped.X;
        r.Top = snapped.Y;
        r.Right = snapped.Right;
        r.Bottom = snapped.Bottom;
        Marshal.StructureToPtr(r, pointer, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public PixelRect Bounds => PixelRect.FromEdges(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")]
    private static extern nint GetTopWindow(nint parent);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint direction);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect rect);
}
