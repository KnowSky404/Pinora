using System.Runtime.InteropServices;
using Pinora.Core;

namespace Pinora.Platform.Windows;

public sealed record ClipboardPin(byte[]? Data = null, string? Text = null, string? File = null);

public static class ImageClipboard
{
    public static ClipboardPin Read()
    {
        if (!OpenClipboard(0))
            throw new InvalidOperationException("Clipboard busy.");
        try
        {
            foreach (uint format in new uint[] { RegisterClipboardFormat("image/gif"), RegisterClipboardFormat("PNG"),
                RegisterClipboardFormat("image/png"), 17, 8, 15, 13 })
            {
                if (format == 0 || !IsClipboardFormatAvailable(format))
                    continue;
                nint handle = GetClipboardData(format);
                if (format == 15)
                {
                    if (DragQueryFile(handle, uint.MaxValue, null, 0) != 1)
                        throw new InvalidDataException();
                    var chars = new char[4097];
                    uint n = DragQueryFile(handle, 0, null, 0);
                    if (n is 0 or > 4096 || DragQueryFile(handle, 0, chars, (uint)chars.Length) != n)
                        throw new InvalidDataException();
                    return new(File: new string(chars, 0, (int)n));
                }
                nuint size = GlobalSize(handle);
                if (size is 0 or > GifPlan.MaxBytes)
                    throw new InvalidDataException("Invalid clipboard image size.");
                nint pointer = GlobalLock(handle);
                if (pointer == 0)
                    throw new InvalidOperationException("Could not read clipboard.");
                try
                {
                    if (format == 13)
                    {
                        string text = Marshal.PtrToStringUni(pointer, Math.Min((int)size / 2, 4097))!;
                        int end = text.IndexOf('\0');
                        if (end < 0)
                            throw new InvalidDataException();
                        return new(Text: text[..end]);
                    }
                    var data = new byte[(int)size];
                    Marshal.Copy(pointer, data, 0, data.Length);
                    return new(Data: format is 17 or 8 ? PinContent.BitmapFile(data) : data);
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(nint drop, uint index, [Out] char[]? path, uint size);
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
