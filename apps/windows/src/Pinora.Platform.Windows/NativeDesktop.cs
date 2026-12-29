using System.ComponentModel;
using System.Runtime.InteropServices;
using Pinora.Core;

namespace Pinora.Platform.Windows;

public readonly record struct MonitorInfo(nint Handle, PixelRect Bounds, PixelRect WorkArea);

public static class NativeDesktop
{
    public const int HotkeyMessage = 0x0312;
    public const int DisplayChangeMessage = 0x007e;
    public const int SettingChangeMessage = 0x001a;
    public const int DpiChangeMessage = 0x02e0;

    public static MonitorInfo[] EnumerateMonitors()
    {
        List<MonitorInfo> monitors = [];
        int error = 0;
        bool enumerated = EnumDisplayMonitors(0, 0, (nint monitor, nint dc, nint rect, nint data) =>
        {
            MonitorDetails details = new() { Size = Marshal.SizeOf<MonitorDetails>() };
            if (!GetMonitorInfo(monitor, ref details))
            {
                error = Marshal.GetLastPInvokeError();
                return false;
            }

            monitors.Add(new(monitor, details.Monitor.ToPixels(), details.Work.ToPixels()));
            return true;
        }, 0);
        if (!enumerated)
            throw new Win32Exception(error == 0 ? Marshal.GetLastPInvokeError() : error);
        if (monitors.Count == 0)
            throw new InvalidOperationException("No interactive display is available.");

        return monitors.OrderBy(monitor => monitor.Bounds.X).ThenBy(monitor => monitor.Bounds.Y)
            .ThenBy(monitor => monitor.Handle).ToArray();
    }

    public static PixelPoint CursorPosition()
    {
        if (!GetCursorPos(out Point point))
            throw new Win32Exception();

        return new(point.X, point.Y);
    }

    // Hide the newly created HWND from composition until WPF has painted the frozen frame.
    // Unsupported DWM attributes are optional (for example on a remote desktop).
    public static bool PrepareOverlay(nint handle)
    {
        const int disableTransitions = 3, cornerPreference = 33;
        int enabled = 1, square = 1;
        _ = DwmSetWindowAttribute(handle, disableTransitions, ref enabled, sizeof(int));
        _ = DwmSetWindowAttribute(handle, cornerPreference, ref square, sizeof(int));
        return CloakOverlay(handle, true);
    }

    public static bool CloakOverlay(nint handle, bool hidden)
    {
        const int cloak = 13;
        int value = hidden ? 1 : 0;
        return DwmSetWindowAttribute(handle, cloak, ref value, sizeof(int)) >= 0;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint handle, int attribute, ref int value, int size);

    public static void PlaceWindow(nint window, PixelRect bounds)
    {
        const uint noZOrderOrActivation = 0x0004 | 0x0010;
        if (!SetWindowPos(window, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, noZOrderOrActivation))
            throw new Win32Exception();
    }

    public static void RaiseWithoutActivation(nint window)
    {
        const uint keepSizePositionAndFocus = 0x0001 | 0x0002 | 0x0010;
        if (!SetWindowPos(window, 0, 0, 0, 0, 0, keepSizePositionAndFocus))
            throw new Win32Exception();
    }

    public static int RegisterCaptureHotkey(nint window, int id, int virtualKey, CaptureShortcut shortcut)
    {
        uint modifiers = 0x4000; // MOD_NOREPEAT
        if (shortcut.Windows) modifiers |= 0x0008; // MOD_WIN
        if (shortcut.Control) modifiers |= 0x0002;
        if (shortcut.Alt) modifiers |= 0x0001;
        if (shortcut.Shift) modifiers |= 0x0004;
        return RegisterHotKey(window, id, modifiers, (uint)virtualKey) ? 0 : Marshal.GetLastPInvokeError();
    }

    public static void ReleaseHotkey(nint window, int id) => UnregisterHotKey(window, id);

    public static void WaitForComposition() => Marshal.ThrowExceptionForHR(DwmFlush());

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorDetails info);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly PixelRect ToPixels() => PixelRect.FromEdges(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorDetails
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }
}
