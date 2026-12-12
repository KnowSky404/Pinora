using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Pinora.Platform.Windows;

public static class LocalOcr
{
    public static async Task<string> RecognizeAsync(byte[] pixels, int width, int height, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Install the OCR language component in Windows Settings.");
        if (width > OcrEngine.MaxImageDimension || height > OcrEngine.MaxImageDimension)
            throw new InvalidOperationException("The selection exceeds the Windows OCR limit. Select a smaller area.");

        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
        using var writer = new DataWriter();
        writer.WriteBytes(pixels);
        bitmap.CopyFromBuffer(writer.DetachBuffer());
        token.ThrowIfCancellationRequested();
        var result = await engine.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return string.Join(Environment.NewLine, result.Lines.Select(line => line.Text)).Trim();
    }
}
