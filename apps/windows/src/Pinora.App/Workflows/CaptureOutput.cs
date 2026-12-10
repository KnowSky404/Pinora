using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Pinora.App.Workflows;

public static class CaptureOutput
{
    public static async Task Copy(BitmapSource bitmap)
    {
        byte[] png = await Task.Run(() =>
        {
            using MemoryStream bytes = new();
            WritePng(bitmap, bytes);
            return bytes.ToArray();
        });
        using MemoryStream pngStream = new(png, writable: false);
        var data = new DataObject();
        data.SetImage(bitmap);
        data.SetData("PNG", pngStream, false);

        const int clipboardUnavailable = unchecked((int)0x800401D0);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return;
            }
            catch (COMException error) when (error.HResult == clipboardUnavailable && attempt < 4)
            {
                await Task.Delay(40);
            }
        }
    }

    public static void Save(BitmapSource bitmap, string path)
    {
        string destination = Path.GetFullPath(path);
        string temp = Path.Combine(Path.GetDirectoryName(destination)!, $".pinora-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (FileStream stream = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                WritePng(bitmap, stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, destination, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temp);
        }
    }

    private static void WritePng(BitmapSource bitmap, Stream file)
    {
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(file);
    }
}
