using System.Runtime.InteropServices;
using Pinora.Core;

namespace Pinora.Platform.Windows;

public static class ImageClipboard
{
    public static byte[] Read()
    {
        if (!OpenClipboard(0))
            throw new InvalidOperationException("Clipboard busy.");
        try
        {
            foreach (string name in new[] { "image/gif", "PNG", "image/png" })
            {
                uint format = RegisterClipboardFormat(name);
                if (format == 0 || !IsClipboardFormatAvailable(format))
                    continue;
                nint handle = GetClipboardData(format);
                nuint size = GlobalSize(handle);
                if (size is 0 or > GifPlan.MaxBytes)
                    throw new InvalidDataException("Invalid clipboard image size.");
                nint pointer = GlobalLock(handle);
                if (pointer == 0)
                    throw new InvalidOperationException("Could not read clipboard.");
                try
                {
                    var data = new byte[(int)size];
                    Marshal.Copy(pointer, data, 0, data.Length);
                    return data;
                }
                finally
                {
                    GlobalUnlock(handle);
                }
            }
            throw new InvalidDataException("No encoded image in the clipboard.");
        }
        finally
        {
            CloseClipboard();
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")]
    private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();
    [DllImport("kernel32.dll")]
    private static extern nuint GlobalSize(nint handle);
    [DllImport("kernel32.dll")]
    private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(nint handle);
}
