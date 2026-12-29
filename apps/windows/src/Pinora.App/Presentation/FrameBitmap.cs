using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

public static class FrameBitmap
{
    // JPEG and OCR cannot represent transparency. Composite premultiplied channels over white.
    internal static BitmapSource OnWhite(BitmapSource source, CancellationToken token = default)
    {
        if (source.Format != PixelFormats.Pbgra32 && source.Format != PixelFormats.Bgra32)
            return source;
        var pixels = WhitePixels(source, token);
        var result = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, source.PixelWidth * 4);
        result.Freeze();
        return result;
    }

    internal static byte[] WhitePixels(BitmapSource source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int stride = checked(source.PixelWidth * 4);
        var pixels = new byte[checked(stride * source.PixelHeight)];
        if (source.Format == PixelFormats.Bgr32)
        {
            source.CopyPixels(pixels, stride, 0);
            return pixels;
        }
        BitmapSource premultiplied = source.Format == PixelFormats.Pbgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        premultiplied.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if ((i & 0xffff) == 0) token.ThrowIfCancellationRequested();
            int white = 255 - pixels[i + 3];
            for (int channel = 0; channel < 3; channel++)
                pixels[i + channel] = (byte)Math.Min(255, pixels[i + channel] + white);
            pixels[i + 3] = 255;
        }
        return pixels;
    }

    private static byte[] Buffer(CapturedFrame frame)
    {
        if (!MemoryMarshal.TryGetArray(frame.Pixels, out ArraySegment<byte> pixels) ||
            pixels.Array == null || pixels.Offset != 0)
        {
            throw new InvalidOperationException("Capture frame is not backed by a complete pixel array.");
        }

        return pixels.Array;
    }

    internal static BitmapSource Crop(CapturedFrame[] frames, PixelRect area, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var frame = frames[FrameCrop.LastVisibleIndex(frames, area)];
        var bounds = frame.Bounds;
        _ = CapturedFrame.ByteCount(area);

        // Copy just the selected rows into WPF storage. Do not retain a larger source via CroppedBitmap.
        var bitmap = new WriteableBitmap(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null);
        if (bounds.Intersect(area) == area)
        {
            token.ThrowIfCancellationRequested();
            var source = new Int32Rect(area.X - bounds.X, area.Y - bounds.Y, area.Width, area.Height);
            bitmap.WritePixels(source, Buffer(frame), frame.Stride, 0, 0);
        }
        else
            WriteDisplays(bitmap, frames, area, token);

        token.ThrowIfCancellationRequested();
        bitmap.Freeze();
        token.ThrowIfCancellationRequested();
        return bitmap;
    }

    internal static void WriteDisplays(WriteableBitmap bitmap, CapturedFrame[] frames, PixelRect area, CancellationToken token)
    {
        // Only gaps need a buffer. Draw the displays in order so the last visible pixel wins.
        Write(FrameCrop.PossibleGaps(frames, area), null);
        foreach (var frame in frames)
            Write(frame.Bounds.Intersect(area), frame);

        void Write(PixelRect part, CapturedFrame? frame)
        {
            if (part.IsEmpty) return;
            const int capacity = 512 * 1024 / CapturedFrame.BytesPerPixel;
            int width = Math.Min(part.Width, capacity);
            int height = Math.Min(part.Height, capacity / width);
            int stride = frame?.Stride ?? width * CapturedFrame.BytesPerPixel;
            var pixels = frame == null ? new byte[stride * height] : Buffer(frame);
            for (int y = 0; y < part.Height; y += height)
            for (int x = 0; x < part.Width; x += width)
            {
                token.ThrowIfCancellationRequested();
                int left = part.X + x, top = part.Y + y;
                var source = new Int32Rect(frame == null ? 0 : left - frame.Bounds.X,
                    frame == null ? 0 : top - frame.Bounds.Y, Math.Min(width, part.Width - x), Math.Min(height, part.Height - y));
                bitmap.WritePixels(source, pixels, stride, left - area.X, top - area.Y);
            }
        }
    }

    public static BitmapSource Create(CapturedFrame frame)
    {
        var bitmap = BitmapSource.Create(frame.Bounds.Width, frame.Bounds.Height, 96, 96,
            PixelFormats.Bgr32, null, Buffer(frame), frame.Stride);
        bitmap.Freeze();
        return bitmap;
    }
}
