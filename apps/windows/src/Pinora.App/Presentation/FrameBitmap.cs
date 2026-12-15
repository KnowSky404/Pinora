using System;
using System.Runtime.InteropServices;
using System.Threading;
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

    public static BitmapSource Create(CapturedFrame frame)
    {
        if (!MemoryMarshal.TryGetArray(frame.Pixels, out ArraySegment<byte> pixels) ||
            pixels.Array == null || pixels.Offset != 0)
        {
            throw new InvalidOperationException("Capture frame is not backed by a complete pixel array.");
        }

        var bitmap = BitmapSource.Create(frame.Bounds.Width, frame.Bounds.Height, 96, 96,
            PixelFormats.Bgr32, null, pixels.Array, frame.Stride);
        bitmap.Freeze();
        return bitmap;
    }
}
