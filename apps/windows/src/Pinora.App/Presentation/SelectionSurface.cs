using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class SelectionSurface : FrameworkElement
{
    private static readonly Brush Shade = CreateShade();
    private static readonly Pen Outline = CreateOutline();
    private readonly BitmapSource image;
    private readonly PixelRect display;
    private PixelRect selection;

    public SelectionSurface(BitmapSource image, PixelRect display)
    {
        this.image = image;
        this.display = display;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        SnapsToDevicePixels = true;
    }

    public void Update(PixelRect region)
    {
        PixelRect clipped = display.Intersect(region);
        if (clipped == selection)
            return;

        selection = clipped;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        Rect full = new(RenderSize);
        drawing.DrawImage(image, full);
        if (selection.IsEmpty)
        {
            drawing.DrawRectangle(Shade, null, full);
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Rect opening = new((selection.X - display.X) / dpi.DpiScaleX,
            (selection.Y - display.Y) / dpi.DpiScaleY,
            selection.Width / dpi.DpiScaleX, selection.Height / dpi.DpiScaleY);
        drawing.DrawGeometry(Shade, null,
            new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(opening)));
        drawing.DrawRectangle(null, Outline, opening);
    }

    private static Brush CreateShade()
    {
        var shade = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
        shade.Freeze();
        return shade;
    }

    private static Pen CreateOutline()
    {
        var pen = new Pen(Brushes.DeepSkyBlue, 1);
        pen.Freeze();
        return pen;
    }
}
