using System;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

public static class FrameBitmap
{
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
