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
            var source = new Int32Rect(area.X - bounds.X, area.Y - bounds.Y, area.Width, area.Height);
            bitmap.WritePixels(source, Buffer(frame), frame.Stride, 0, 0);
        }
        else
            WriteDisplays(bitmap, frames, area, token);

        bitmap.Freeze();
        token.ThrowIfCancellationRequested();
        return bitmap;
    }

    private static void WriteDisplays(WriteableBitmap bitmap, CapturedFrame[] frames, PixelRect area, CancellationToken token)
    {
        // Use full rows when possible. Even a single extremely wide row stays within the byte budget.
        const int capacity = 512 * 1024 / CapturedFrame.BytesPerPixel;
        int width = Math.Min(area.Width, capacity);
        int height = Math.Min(area.Height, capacity / width);
        var buffer = new byte[width * height * CapturedFrame.BytesPerPixel];
        for (int y = 0; y < area.Height; y += height)
        for (int x = 0; x < area.Width; x += width)
        {
            token.ThrowIfCancellationRequested();
            var region = new PixelRect(area.X + x, area.Y + y, Math.Min(width, area.Width - x), Math.Min(height, area.Height - y));
            int stride = region.Width * CapturedFrame.BytesPerPixel;
            FrameCrop.CopyRegion(frames, region, buffer.AsSpan(0, stride * region.Height));
            bitmap.WritePixels(new Int32Rect(0, 0, region.Width, region.Height), buffer, stride, x, y);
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
