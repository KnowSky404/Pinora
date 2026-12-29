using Pinora.Core;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Pinora.Platform.Windows;

public sealed class MissingOcrLanguageException() : InvalidOperationException(
    "Install the OCR language component in Windows Settings.") { }

public static class LocalOcr
{
    public static async Task<string> RecognizeAsync(byte[] pixels, int width, int height, CancellationToken token) =>
        (await ReadAsync(pixels, width, height, null, token).ConfigureAwait(false)).Text;

    public static string[] Languages() => OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToArray();

    public static async Task<Recognition> ReadAsync(byte[] pixels, int width, int height, string? language, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Recognition.Fits(width, height) || pixels.Length != width * height * 4)
            throw new ArgumentException("Invalid OCR dimensions.");
        var engine = (language == null ? OcrEngine.TryCreateFromUserProfileLanguages()
            : OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language(language)))
            ?? throw new MissingOcrLanguageException();
        if (width > OcrEngine.MaxImageDimension || height > OcrEngine.MaxImageDimension)
            throw new InvalidOperationException("The selection exceeds the Windows OCR limit. Select a smaller area.");

        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
        using var writer = new DataWriter();
        writer.WriteBytes(pixels);
        bitmap.CopyFromBuffer(writer.DetachBuffer());
        token.ThrowIfCancellationRequested();
        var result = await engine.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var text = new StringBuilder();
        List<TextFragment> words = [];
        int bytes = 0;
        int lineIndex = 0;
        foreach (var line in result.Lines)
        {
            token.ThrowIfCancellationRequested();
            string value = Recognition.NormalizeLine(line.Text);
            bytes += Encoding.UTF8.GetByteCount(value) + (text.Length > 0 ? Environment.NewLine.Length : 0);
            if (bytes > Recognition.MaxBytes)
                throw new InvalidDataException("Text exceeds the recognition limit.");
            if (text.Length > 0)
                text.AppendLine();
            text.Append(value);
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;
                if (Recognition.ClipWord(r.X, r.Y, r.Width, r.Height, width, height) is not { } box)
                    continue;
                if (words.Count >= Recognition.MaxWords)
                    throw new InvalidDataException("Too many OCR words.");
                words.Add(new(word.Text, box, lineIndex));
            }
            lineIndex++;
        }
        return new(text.ToString().Trim(), engine.RecognizerLanguage.LanguageTag, words);
    }
}
