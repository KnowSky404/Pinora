using System.Text;
using Pinora.Core;
using ZXing;

namespace Pinora.Platform.Windows;

public static class OfflineCodes
{
    public static Recognition Scan(byte[] bgr, int width, int height, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Recognition.Fits(width, height) || bgr.Length != width * height * 4)
            throw new ArgumentException("Invalid scan dimensions.");
        byte[] gray = new byte[width * height];
        for (int i = 0; i < gray.Length; i++)
        {
            if ((i & 4095) == 0)
                token.ThrowIfCancellationRequested();
            int offset = i * 4;
            gray[i] = (byte)((77 * bgr[offset + 2] + 150 * bgr[offset + 1] + 29 * bgr[offset]) >> 8);
        }

        var reader = new BarcodeReaderGeneric { AutoRotate = true };
        reader.Options.PossibleFormats =
        [
            BarcodeFormat.QR_CODE, BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.CODE_93,
            BarcodeFormat.EAN_8, BarcodeFormat.EAN_13, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
            BarcodeFormat.ITF, BarcodeFormat.CODABAR
        ];
        reader.Options.TryInverted = true;
        reader.Options.TryHarder = true;
        var codes = reader.DecodeMultiple(gray, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        token.ThrowIfCancellationRequested();
        var output = new StringBuilder();
        int bytes = 0;
        foreach (var code in codes ?? [])
        {
            if (string.IsNullOrEmpty(code.Text))
                continue;
            bytes += Encoding.UTF8.GetByteCount(code.Text) + (output.Length == 0 ? 0 : 2);
            if (bytes > Recognition.MaxBytes)
                throw new InvalidDataException("Scan output exceeds the text limit.");
            if (output.Length > 0)
                output.Append("\n\n");
            output.Append(code.Text);
        }
        return new(output.ToString(), null, []);
    }
}
