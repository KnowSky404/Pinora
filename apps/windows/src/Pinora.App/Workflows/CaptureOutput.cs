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

    internal static void Save(BitmapSource bitmap, SaveTarget target, int quality = 90, CancellationToken token = default)
    {
        BitmapEncoder? encoder = Path.GetExtension(target.FileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = quality },
            ".png" => new PngBitmapEncoder(),
            ".webp" => null,
            _ => throw new InvalidOperationException(Ui.UseAPngJpgJpegOr)
        };
        Encode(bitmap, encoder, Path.GetDirectoryName(target.FileName)!, target.Commit, token);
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
                    WriteWebp(stream, bitmap, token);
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

    internal static void WriteWebp(Stream target, BitmapSource bitmap, CancellationToken token)
    {
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        if (width > WebpLossless.MaxDimension || height > WebpLossless.MaxDimension)
            throw new InvalidOperationException($"WebP dimensions cannot exceed {WebpLossless.MaxDimension}.");
        var bgra = System.Windows.Media.PixelFormats.Bgra32;
        var source = bitmap.Format == bgra ? bitmap : new FormatConvertedBitmap(bitmap, bgra, null, 0);
        WebpLossless.WriteRows(target, width, height, token, (row, count, buffer) =>
            source.CopyPixels(new Int32Rect(0, row, width, count), buffer, width * 4, 0));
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
