using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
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

    internal static BitmapSource Crop(CapturedFrame[] frames, PixelRect area, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var frame = frames[FrameCrop.LastVisibleIndex(frames, area)];
        var bounds = frame.Bounds;
        if (bounds.Intersect(area) != area)
            return ComposeDisplays(frames, area, token);

        // Copy just the selected rows into WPF storage. Do not retain a larger source via CroppedBitmap.
        var bitmap = new WriteableBitmap(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null);
        token.ThrowIfCancellationRequested();
        var source = new Int32Rect(area.X - bounds.X, area.Y - bounds.Y, area.Width, area.Height);
        bitmap.WritePixels(source, Buffer(frame), frame.Stride, 0, 0);
        bitmap.Freeze();
        token.ThrowIfCancellationRequested();
        return bitmap;
    }

    private static BitmapSource ComposeDisplays(CapturedFrame[] frames, PixelRect area, CancellationToken token)
    {
        // A new unnamed page-file mapping starts zeroed, including gaps between displays.
        int length = CapturedFrame.ByteCount(area);
        int stride = area.Width * CapturedFrame.BytesPerPixel;
        using var section = MemoryMappedFile.CreateNew(null, length);
        // Populate independent row bands concurrently on large selections, in display order within each band.
        int bands = length < 16 * 1024 * 1024 ? 1 : Math.Min(3, Math.Min(Environment.ProcessorCount, area.Height));
        if (bands == 1) Write(0);
        else
        {
            try { Parallel.For(0, bands, new ParallelOptions { CancellationToken = token }, Write); }
            catch (AggregateException error)
            {
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException(Ui.PinoraCouldNotCompleteThisCapture, error);
            }
        }

        // All writers are closed. WIC retains its own read-only view after the section handle closes.
        token.ThrowIfCancellationRequested();
        var bitmap = Imaging.CreateBitmapSourceFromMemorySection(section.SafeMemoryMappedFileHandle.DangerousGetHandle(),
            area.Width, area.Height, PixelFormats.Bgr32, stride, 0);
        bitmap.Freeze();
        token.ThrowIfCancellationRequested();
        return bitmap;

        void Write(int index)
        {
            int y = area.Height * index / bands;
            int rows = area.Height * (index + 1) / bands - y;
            var part = area with { Y = area.Y + y, Height = rows };
            using var target = section.CreateViewStream(y * stride, rows * stride, MemoryMappedFileAccess.Write);
            const int block = 512 * 1024;
            foreach (var (position, pixels) in FrameCrop.Segments(frames, part))
            {
                var source = Segment(pixels);
                target.Position = position;
                for (int i = 0; i < source.Count; i += block)
                {
                    token.ThrowIfCancellationRequested();
                    // The array overload avoids Stream.Write(span)'s shared temporary array.
                    target.Write(source.Array!, source.Offset + i, Math.Min(block, source.Count - i));
                }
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
