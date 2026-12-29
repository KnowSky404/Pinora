using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pinora.Windows.Tests;

internal sealed class CancellingBitmap(CancellationTokenSource lifetime) : BitmapSource
{
    public override int PixelWidth => 641;
    public override int PixelHeight => 481;
    public override PixelFormat Format => PixelFormats.Bgra32;
    protected override Freezable CreateInstanceCore() => new CancellingBitmap(lifetime);
    public int LargestBuffer { get; private set; }
    public int Reads { get; private set; }

    public override void CopyPixels(Int32Rect sourceRect, Array pixels, int stride, int offset)
    {
        LargestBuffer = Math.Max(LargestBuffer, pixels.Length);
        if (++Reads == 2) lifetime.Cancel();
    }
}
