using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Workflows;

internal sealed record Animation(BitmapSource[] Frames, GifPlan Plan, byte[] Original);
internal sealed record ImportedImage(BitmapSource Image, Animation? Animation = null, bool FirstOnly = false,
    string? Text = null, PixelColor? Color = null);

internal static class ImageImport
{
    internal static byte[] ReadFile(string path, int maxBytes = GifPlan.MaxBytes)
    {
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path.AsSpan(2).Contains(':') || new DriveInfo(path[..3]).DriveType == DriveType.Network)
            throw new InvalidDataException();
        var info = new FileInfo(path);
        for (DirectoryInfo? d = info.Directory; d != null; d = d.Parent)
            if (d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException();
        if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length <= 0 || file.Length > maxBytes)
            throw new InvalidDataException("Invalid file length.");
        var data = new byte[(int)file.Length];
        file.ReadExactly(data);
        return data;
    }

    internal static ImportedImage Decode(byte[] data, long budget, CancellationToken token, bool targa = false)
    {
        token.ThrowIfCancellationRequested();
        if (data.Length is <= 0 or > GifPlan.MaxBytes)
            throw new InvalidDataException();
        if (data.AsSpan().StartsWith("GIF"u8))
            return DecodeGif(data, GifPlan.Inspect(data, budget, token), token);

        bool icon = data is [0, 0, 1, 0, ..];
        if (icon)
            data = PinContent.Icon(data);
        if (data is [73, 73, 42, 0, ..] or [77, 77, 0, 42, ..])
            data = PinContent.FirstTiffPage(data);
        if ((targa || data.AsSpan().EndsWith("TRUEVISION-XFILE.\0"u8)) && data is not
            ([137, 80, 78, 71, ..] or [255, 216, 255, ..] or [66, 77, ..] or [73, 73, 42, 0, ..]
                or [77, 77, 0, 42, ..] or [0, 0, 1, 0, ..]))
        {
            var decoded = Targa.Decode(data, budget, token);
            return new(Create(decoded.Pixels, decoded.Width, decoded.Height));
        }

        // Limit decoding to the built-in codecs. Delay pixel decoding until dimensions are checked.
        using var stream = new MemoryStream(data, writable: false);
        const BitmapCreateOptions options = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation;
        const BitmapCacheOption cache = BitmapCacheOption.None;
        BitmapDecoder decoder = data switch
        {
            [137, 80, 78, 71, 13, 10, 26, 10, ..] => new PngBitmapDecoder(stream, options, cache),
            [255, 216, 255, ..] => new JpegBitmapDecoder(stream, options, cache),
            [66, 77, ..] => new BmpBitmapDecoder(stream, options, cache),
            [0, 0, 1, 0, ..] => new IconBitmapDecoder(stream, options, cache),
            [73, 73, 42, 0, ..] or [77, 77, 0, 42, ..] => new TiffBitmapDecoder(stream, options, cache),
            _ => throw new InvalidDataException("Unsupported image type.")
        };
        var frame = decoder.Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if (width is <= 0 or > 16384 || height is <= 0 or > 16384 || (long)width * height > budget)
            throw new InvalidDataException("Image exceeds the pin budget.");
        if (icon && (width != (data[6] == 0 ? 256 : data[6]) || height != (data[7] == 0 ? 256 : data[7])))
            throw new InvalidDataException();
        var pixels = ReadBgra(frame);
        token.ThrowIfCancellationRequested();
        return new(Create(pixels, width, height));
    }

    private static byte[] ReadBgra(BitmapSource frame)
    {
        var pixels = new byte[checked(frame.PixelWidth * frame.PixelHeight * 4)];
        BitmapSource bgra = frame.Format == PixelFormats.Bgra32
            ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        bgra.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        return pixels;
    }

    private static BitmapSource Create(byte[] pixels, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static ImportedImage DecodeGif(byte[] data, GifPlan plan, CancellationToken token)
    {
        if (plan.FirstOnly)
        {
            data = data[..(plan.EncodedLength + 1)];
            data[^1] = 0x3b;
        }
        else if (plan.EncodedLength < data.Length)
            data = data[..plan.EncodedLength];

        using var stream = new MemoryStream(data, writable: false);
        var decoder = new GifBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        if (decoder.Frames.Count != plan.Frames.Count)
            throw new InvalidDataException("Unexpected GIF frame count.");
        var frames = new BitmapSource[plan.Frames.Count];
        var canvas = new byte[plan.Width * plan.Height * 4];
        if (!plan.Frames[0].Transparent)
            MemoryMarshal.Cast<byte, uint>(canvas.AsSpan()).Fill(plan.Background);

        for (int i = 0; i < frames.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var step = plan.Frames[i];
            var box = step.Region;
            var frame = decoder.Frames[i];
            if (frame.PixelWidth != box.Width || frame.PixelHeight != box.Height)
                throw new InvalidDataException("Unexpected GIF frame geometry.");

            var restore = step.Disposal == 3 ? (byte[])canvas.Clone() : null;
            var pixels = ReadBgra(frame);
            for (int y = 0; y < box.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < box.Width; x++)
                {
                    int p = (y * box.Width + x) * 4;
                    if (pixels[p + 3] != 0)
                        pixels.AsSpan(p, 4).CopyTo(canvas.AsSpan(((box.Y + y) * plan.Width + box.X + x) * 4, 4));
                }
            }
            frames[i] = Create(canvas, plan.Width, plan.Height);
            if (restore != null)
                canvas = restore;
            else if (step.Disposal == 2)
            {
                for (int y = box.Y; y < box.Bottom; y++)
                    MemoryMarshal.Cast<byte, uint>(canvas.AsSpan()).Slice(y * plan.Width + box.X, box.Width)
                        .Fill(step.Transparent ? 0u : plan.Background);
            }
        }
        return new(frames[0], frames.Length > 1 ? new Animation(frames, plan, data) : null, plan.FirstOnly);
    }
}
