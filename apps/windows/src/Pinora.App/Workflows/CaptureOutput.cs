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
        using MemoryStream pngStream = await Task.Run(() => EncodeClipboardPng(bitmap, token), token);
        token.ThrowIfCancellationRequested();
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

    private static Task WriteClipboard(DataObject data, CancellationToken token) =>
        RetryClipboard(() => Clipboard.SetDataObject(data, copy: true), token);

    internal static async Task RetryClipboard(Action write, CancellationToken token)
    {
        const int clipboardUnavailable = unchecked((int)0x800401D0);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                write();
                return;
            }
            catch (ExternalException error) when (error.HResult == clipboardUnavailable && attempt < 4)
            {
                await Task.Delay(40, token);
            }
        }
    }

    public static void Save(BitmapSource bitmap, string path, int quality = 90, CancellationToken token = default)
    {
        string destination = Path.GetFullPath(path);
        BitmapEncoder? encoder = Path.GetExtension(destination).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = quality },
            ".png" => new PngBitmapEncoder(),
            ".webp" => null,
            _ => throw new InvalidOperationException(Ui.UseAPngJpgJpegOr)
        };
        Encode(bitmap, encoder, Path.GetDirectoryName(destination)!, temp => File.Move(temp, destination, overwrite: true), token);
    }

    internal static string QuickSave(BitmapSource bitmap, string downloads, CapturePreferences preferences,
        DateTime local, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string template = preferences.OutputNameTemplate ?? OutputName.Default;
        OutputName.Render(template, local, 1000);
        bool jpeg = preferences.Format == "jpeg";
        string extension = jpeg ? ".jpg" : preferences.Format == "webp" ? ".webp" : ".png";
        BitmapEncoder? encoder = preferences.Format == "webp" ? null : jpeg ? new JpegBitmapEncoder { QualityLevel = preferences.JpegQuality } : new PngBitmapEncoder();
        string? saved = null;
        void Write(string directory) => Encode(bitmap, encoder, directory, temp =>
        {
            for (int number = 1; number <= 1000; number++)
            {
                token.ThrowIfCancellationRequested();
                string target = Path.Combine(directory, OutputName.Render(template, local, number) + extension);
                try
                {
                    File.Move(temp, target, overwrite: false);
                    // Keep the resolved extended path for publishing, but use shell syntax for Explorer.
                    saved = target.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
                        ? @"\\" + target[8..]
                        : target.StartsWith(@"\\?\", StringComparison.Ordinal) && target.Length > 6 && target[5] == ':'
                            ? target[4..] : target;
                    return;
                }
                catch (IOException error) when ((error.HResult & 0xffff) is 80 or 183 || File.Exists(target) || Directory.Exists(target))
                {
                    // Another writer may have claimed this candidate since encoding started.
                }
            }
            throw new IOException(Ui.NoAvailableQuickSaveName);
        }, token);
        if (preferences.SaveDirectory is { } pattern)
            QuickSaveFolder.WriteConfigured(pattern, Write);
        else
            QuickSaveFolder.Write(downloads, Write);
        return saved ?? throw new IOException(Ui.NoAvailableQuickSaveName);
    }

    private static void Encode(BitmapSource bitmap, BitmapEncoder? encoder, string folder, Action<string> publish, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string temp = Path.Combine(folder, $".pinora-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (FileStream stream = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                if (encoder == null)
                {
                    int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
                    if (w > WebpLossless.MaxDimension || h > WebpLossless.MaxDimension)
                        throw new InvalidOperationException($"WebP dimensions cannot exceed {WebpLossless.MaxDimension}.");
                    var pixels = new byte[CapturedFrame.ByteCount(new(0, 0, w, h))];
                    BitmapSource source = bitmap.Format == System.Windows.Media.PixelFormats.Bgra32
                        ? bitmap : new FormatConvertedBitmap(bitmap, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    source.CopyPixels(pixels, w * 4, 0);
                    WebpLossless.Write(stream, w, h, pixels, token);
                }
                else
                {
                    encoder.Frames.Add(BitmapFrame.Create(encoder is JpegBitmapEncoder ? FrameBitmap.OnWhite(bitmap, token) : bitmap));
                    encoder.Save(stream);
                }
                token.ThrowIfCancellationRequested();
                stream.Flush(flushToDisk: true);
            }

            token.ThrowIfCancellationRequested();
            publish(temp);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temp);
        }
    }

    internal static MemoryStream EncodeClipboardPng(BitmapSource bitmap, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var bytes = new MemoryStream();
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(bytes);
        token.ThrowIfCancellationRequested();
        // Share only the encoded range. The returned view cannot write or expose the backing array.
        return new MemoryStream(bytes.GetBuffer(), 0, checked((int)bytes.Length), writable: false);
    }

    internal static DataObject PrepareClipboard(BitmapSource bitmap, MemoryStream pngStream)
    {
        var data = new DataObject();
        data.SetImage(bitmap);
        data.SetData("PNG", pngStream, false);
        return data;
    }
}
