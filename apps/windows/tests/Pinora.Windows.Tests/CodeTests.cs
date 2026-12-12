using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

public class CodeTests
{
    // Fixed legacy fixtures from crates/pinora-core/src/barcode.rs, independent of the decoder.
    private static readonly string[] Qr =
    [
        "111111101100101111111",
        "100000100100101000001",
        "101110101010101011101",
        "101110101001001011101",
        "101110101111001011101",
        "100000100000001000001",
        "111111101010101111111",
        "000000000110000000000",
        "111100101011010011101",
        "100011011110011110001",
        "011001100100010100011",
        "110110011010100011010",
        "010110101001001100000",
        "000000001011111010111",
        "111111100101011010100",
        "100000100101110001101",
        "101110100011100001110",
        "101110101110100001110",
        "101110101001101001000",
        "100000101011011010001",
        "111111101101111011100",
    ];
    private const string Ean = "10100010110100111011001100100110111101001110101010110011011011001000010101110010011101000100101";

    private static byte[] Fixture(int width, int height, bool qr, bool ean)
    {
        var data = new byte[width * height * 4];
        Array.Fill(data, (byte)255);
        void Draw(string[] rows, int left, int top)
        {
            for (int y = 0; y < rows.Length * 4; y++)
            for (int x = 0; x < rows[0].Length * 4; x++)
                if (rows[y / 4][x / 4] == '1')
                    Array.Clear(data, ((y + top) * width + x + left) * 4, 3);
        }
        if (qr)
            Draw(Qr, 48, 48);
        if (ean)
            Draw(Enumerable.Repeat(Ean, 24).ToArray(), qr ? 320 : 48, 48);
        return data;
    }

    [Fact]
    public void LegacyQrSupportsRotationInversionAndNoResult()
    {
        var pixels = Fixture(180, 180, true, false);
        foreach (var view in new[] { default(PinAppearance), new(1, false, false, true) })
        {
            var frame = view.TransformBgra(pixels, 180, 180, default);
            Assert.Equal("Pinora offline", OfflineCodes.Scan(frame, 180, 180, default).Text);
        }
        Assert.Empty(OfflineCodes.Scan(Fixture(180, 180, false, false), 180, 180, default).Text);
    }

    [Fact]
    public void EanAndQrAreReadWithoutFollowingResultContent()
    {
        Assert.Equal("5901234123457", OfflineCodes.Scan(Fixture(480, 192, false, true), 480, 192, default).Text);
        string[] combined = OfflineCodes.Scan(Fixture(760, 192, true, true), 760, 192, default).Text.Split("\n\n");
        Assert.Contains("Pinora offline", combined);
        Assert.Contains("5901234123457", combined);
    }

    [Fact]
    public void UprightQrDoesNotMaskSidewaysEanOrRepeatAcrossRotations()
    {
        const int width = 520, height = 480;
        var image = Fixture(width, height, true, false);
        var barcode = Fixture(480, 192, false, true);
        var rotated = new PinAppearance(1, false, false, false).TransformBgra(barcode, 480, 192, default);
        for (int y = 0; y < height; y++)
            Array.Copy(rotated, y * 192 * 4, image, (y * width + 300) * 4, 192 * 4);
        var codes = OfflineCodes.Scan(image, width, height, default).Text.Split("\n\n");
        Assert.Contains("Pinora offline", codes);
        Assert.Contains("5901234123457", codes);
        Assert.Equal(2, codes.Length);
    }

    [Fact]
    public void InvalidOrCancelledScansFailBeforeDecoding()
    {
        Assert.Throws<ArgumentException>(() => OfflineCodes.Scan([], 8193, 1, default));
        Assert.Throws<ArgumentException>(() => OfflineCodes.Scan([], 1, 1, default));
        Assert.Throws<OperationCanceledException>(() => OfflineCodes.Scan([], 1, 1, new(true)));
    }
}
