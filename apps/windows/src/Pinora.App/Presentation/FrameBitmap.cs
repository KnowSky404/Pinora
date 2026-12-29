using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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

    private static ArraySegment<byte> Segment(ReadOnlyMemory<byte> pixels) =>
        MemoryMarshal.TryGetArray(pixels, out var segment) ? segment :
            throw new InvalidOperationException("Capture pixels are not backed by a byte array.");

    private static byte[] Buffer(CapturedFrame frame) =>
        Segment(frame.Pixels) is { Offset: 0, Array: { } buffer } ? buffer :
            throw new InvalidOperationException("Capture frame is not backed by a complete pixel array.");

    internal static BitmapSource Crop(IReadOnlyList<CapturedFrame> frames, PixelRect area, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var frame = frames[FrameCrop.LastVisibleIndex(frames, area)];
        int length = CapturedFrame.ByteCount(area);
        var bitmap = new WriteableBitmap(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null);
        token.ThrowIfCancellationRequested();
        var bounds = frame.Bounds;
        if (bounds.Intersect(area) == area)
        {
            // Detach the selected rows without retaining the desktop via CroppedBitmap.
            var source = new Int32Rect(area.X - bounds.X, area.Y - bounds.Y, area.Width, area.Height);
            bitmap.WritePixels(source, Buffer(frame), frame.Stride, 0, 0);
        }
        else
        {
            WriteDisplays(bitmap, frames, area, length, token);
        }
        bitmap.Freeze();
        token.ThrowIfCancellationRequested();
        return bitmap;
    }

    private static void WriteDisplays(WriteableBitmap bitmap, IReadOnlyList<CapturedFrame> frames,
        PixelRect area, int length, CancellationToken token)
    {
        int stride = area.Width * CapturedFrame.BytesPerPixel;
        int bands = length < 16 * 1024 * 1024 ? 1 : Math.Min(3, Math.Min(Environment.ProcessorCount, area.Height));
        var black = new byte[Math.Min(length, 64 * 1024)];
        bitmap.Lock();
        try
        {
            // Only the owning thread touches WPF. Workers finish before the buffer is unlocked.
            nint address = bitmap.BackBuffer;
            if (address == 0 || bitmap.BackBufferStride != stride)
                throw new InvalidOperationException(Ui.PinoraCouldNotCompleteThisCapture);
            if (bands == 1) Write(0);
            else Parallel.For(0, bands, new ParallelOptions { CancellationToken = token }, Write);
            bitmap.AddDirtyRect(new(0, 0, area.Width, area.Height));

            void Write(int index)
            {
                int y = area.Height * index / bands;
                int rows = area.Height * (index + 1) / bands - y;
                var part = area with { Y = area.Y + y, Height = rows };
                WriteBand(frames, part, address + y * stride, black, token);
            }
        }
        catch (AggregateException error)
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException(Ui.PinoraCouldNotCompleteThisCapture, error);
        }
        finally { bitmap.Unlock(); }
    }

    private static void WriteBand(IReadOnlyList<CapturedFrame> frames, PixelRect part, nint start,
        byte[] black, CancellationToken token)
    {
        int capacity = CapturedFrame.ByteCount(part);
        // Gaps stay black, including a band with no visible display.
        for (int i = 0; i < capacity; i += black.Length)
        {
            token.ThrowIfCancellationRequested();
            Marshal.Copy(black, 0, start + i, Math.Min(black.Length, capacity - i));
        }
        foreach (var (offset, pixels) in FrameCrop.Segments(frames, part))
        {
            // Marshal.Copy validates the source only. Constrain each write to this band.
            if (offset < 0 || offset > capacity - pixels.Length)
                throw new InvalidOperationException(Ui.PinoraCouldNotCompleteThisCapture);
            var source = Segment(pixels);
            const int block = 512 * 1024;
            for (int i = 0; i < source.Count; i += block)
            {
                token.ThrowIfCancellationRequested();
                Marshal.Copy(source.Array!, source.Offset + i, start + offset + i, Math.Min(block, source.Count - i));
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
