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

        var reader = new BarcodeReaderGeneric { AutoRotate = false };
        reader.Options.PossibleFormats =
        [
            BarcodeFormat.QR_CODE, BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.CODE_93,
            BarcodeFormat.EAN_8, BarcodeFormat.EAN_13, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
            BarcodeFormat.ITF, BarcodeFormat.CODABAR
        ];
        // AutoRotate stops on the first non-empty pass. A QR in that pass can
        // otherwise hide a sideways linear code. 1D readers try each row both ways.
        reader.Options.TryHarder = true;
        var output = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int bytes = 0;
        void Decode(byte[] plane, int w, int h)
        {
            token.ThrowIfCancellationRequested();
            var codes = reader.DecodeMultiple(plane, w, h, RGBLuminanceSource.BitmapFormat.Gray8);
            token.ThrowIfCancellationRequested();
            foreach (var code in codes ?? [])
            {
                if (string.IsNullOrEmpty(code.Text) || !seen.Add(code.Text))
                    continue;
                bytes += Encoding.UTF8.GetByteCount(code.Text) + (output.Length == 0 ? 0 : 2);
                if (bytes > Recognition.MaxBytes)
                    throw new InvalidDataException("Scan output exceeds the text limit.");
                if (output.Length > 0)
                    output.Append("\n\n");
                output.Append(code.Text);
            }
        }

        void BothPolarities(byte[] plane, int w, int h)
        {
            Decode(plane, w, h);
            for (int i = 0; i < plane.Length; i++)
                plane[i] ^= 255;
            Decode(plane, w, h);
        }

        BothPolarities(gray, width, height);
        var rotated = new byte[gray.Length];
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
                rotated[x * height + height - y - 1] = gray[y * width + x];
        }
        BothPolarities(rotated, height, width);
        return new(output.ToString(), null, []);
    }
}
