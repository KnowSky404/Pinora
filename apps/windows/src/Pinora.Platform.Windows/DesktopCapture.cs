using System.ComponentModel;
using System.Runtime.InteropServices;
using Pinora.Core;

namespace Pinora.Platform.Windows;

public static class DesktopCapture
{
    public static CapturedFrame[] Freeze(MonitorInfo[] monitors, CancellationToken cancellation)
    {
        if (monitors.Sum(monitor => monitor.Bounds.Area) is <= 0 or > CapturedFrame.MaxPixels)
            throw new InvalidOperationException("The display layout exceeds Pinora's capture limit.");

        nint screen = GetDC(0);
        if (screen == 0)
            throw new Win32Exception();

        try
        {
            CapturedFrame[] frames = new CapturedFrame[monitors.Length];
            for (int index = 0; index < monitors.Length; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                frames[index] = ReadDisplay(screen, monitors[index].Bounds);
            }

            if (!monitors.SequenceEqual(NativeDesktop.EnumerateMonitors()))
                throw new InvalidOperationException("The display layout changed. Start a new capture.");

            return frames;
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    public static CapturedFrame Sample(ScrollTarget target, PixelRect area, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        target.Verify(area);
        nint screen = GetDC(0);
        if (screen == 0)
            throw new Win32Exception();
        try
        {
            var frame = ReadDisplay(screen, area);
            token.ThrowIfCancellationRequested();
            target.Verify(area);
            return frame;
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    private static CapturedFrame ReadDisplay(nint screen, PixelRect bounds)
    {
        byte[] pixels = GC.AllocateUninitializedArray<byte>(CapturedFrame.ByteCount(bounds));
        nint memory = CreateCompatibleDC(screen);
        if (memory == 0)
            throw new Win32Exception();

        nint bitmap = 0;
        nint previous = 0;
        try
        {
            BitmapInfoHeader info = new()
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = bounds.Width,
                Height = -bounds.Height,
                Planes = 1,
                BitCount = 32
            };
            bitmap = CreateDIBSection(memory, in info, 0, out nint address, 0, 0);
            if (bitmap == 0)
                throw new Win32Exception();

            previous = SelectObject(memory, bitmap);
            if (previous == 0)
                throw new Win32Exception();

            const uint copyIncludingLayeredWindows = 0x00cc0020 | 0x40000000;
            if (!BitBlt(memory, 0, 0, bounds.Width, bounds.Height, screen, bounds.X, bounds.Y, copyIncludingLayeredWindows))
                throw new Win32Exception();

            if (!GdiFlush())
                throw new InvalidOperationException("Windows did not finish copying the desktop.");

            Marshal.Copy(address, pixels, 0, pixels.Length);
            return new CapturedFrame(bounds, pixels);
        }
        finally
        {
            if (previous != 0)
                SelectObject(memory, previous);
            DeleteDC(memory);
            if (bitmap != 0)
                DeleteObject(bitmap);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateDIBSection(nint dc, in BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint SelectObject(nint dc, nint obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int xSource, int ySource, uint rasterOperation);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint obj);
}
