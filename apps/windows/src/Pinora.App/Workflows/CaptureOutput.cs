using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

public static class CaptureOutput
{
    public static async Task Copy(BitmapSource bitmap, CancellationToken token = default)
    {
        using MemoryStream pngStream = await Task.Run(() => EncodeClipboardPng(bitmap), token);
        await WriteClipboard(PrepareClipboard(bitmap, pngStream), token);
    }

    internal static async Task CopyGif(BitmapSource first, byte[] original, CancellationToken token)
    {
        using var stream = new MemoryStream(original, writable: false);
        var data = new DataObject();
        data.SetImage(first);
        data.SetData("image/gif", stream, false);
        await WriteClipboard(data, token);
    }

    private static async Task WriteClipboard(DataObject data, CancellationToken token)
    {
        const int clipboardUnavailable = unchecked((int)0x800401D0);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                Clipboard.SetDataObject(data, copy: true);
                return;
            }
            catch (COMException error) when (error.HResult == clipboardUnavailable && attempt < 4)
            {
                await Task.Delay(40, token);
            }
        }
    }

    public static void Save(BitmapSource bitmap, string path, int quality = 90)
    {
        string destination = Path.GetFullPath(path);
        BitmapEncoder encoder = Path.GetExtension(destination).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = quality },
            ".png" => new PngBitmapEncoder(),
            _ => throw new InvalidOperationException("Use a .png, .jpg or .jpeg extension.")
        };
        Encode(bitmap, encoder, Path.GetDirectoryName(destination)!, temp => File.Move(temp, destination, overwrite: true));
    }

    internal static void QuickSave(BitmapSource bitmap, string downloads, CapturePreferences preferences,
        DateTime local, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string template = preferences.OutputNameTemplate ?? OutputName.Default;
        OutputName.Render(template, local, 1000);
        bool jpeg = preferences.Format == "jpeg";
        string extension = jpeg ? ".jpg" : ".png";
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder { QualityLevel = preferences.JpegQuality } : new PngBitmapEncoder();
        void Write(string directory) => Encode(bitmap, encoder, directory, temp =>
        {
            for (int number = 1; number <= 1000; number++)
            {
                token.ThrowIfCancellationRequested();
                string target = Path.Combine(directory, OutputName.Render(template, local, number) + extension);
                try
                {
                    File.Move(temp, target, overwrite: false);
                    return;
                }
                catch (IOException error) when ((error.HResult & 0xffff) is 80 or 183 || File.Exists(target) || Directory.Exists(target))
                {
                    // Another writer may have claimed this candidate since encoding started.
                }
            }
            throw new IOException("No available quick save name.");
        });
        if (preferences.SaveDirectory is { } pattern)
            QuickSaveFolder.WriteConfigured(pattern, Write);
        else
            QuickSaveFolder.Write(downloads, Write);
    }

    private static void Encode(BitmapSource bitmap, BitmapEncoder encoder, string folder, Action<string> publish)
    {
        string temp = Path.Combine(folder, $".pinora-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (FileStream stream = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                encoder.Frames.Add(BitmapFrame.Create(encoder is JpegBitmapEncoder ? FrameBitmap.OnWhite(bitmap) : bitmap));
                encoder.Save(stream);
                stream.Flush(flushToDisk: true);
            }

            publish(temp);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temp);
        }
    }

    internal static MemoryStream EncodeClipboardPng(BitmapSource bitmap)
    {
        using var bytes = new MemoryStream();
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(bytes);
        return new MemoryStream(bytes.ToArray(), writable: false);
    }

    internal static DataObject PrepareClipboard(BitmapSource bitmap, MemoryStream pngStream)
    {
        var data = new DataObject();
        data.SetImage(bitmap);
        data.SetData("PNG", pngStream, false);
        return data;
    }
}
