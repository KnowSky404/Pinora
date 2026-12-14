using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class SelectionSurface : FrameworkElement
{
    private static readonly Brush Shade = CreateShade();
    private static readonly Pen Outline = CreateOutline();
    private BitmapSource image;
    private readonly PixelRect display;
    private PixelRect selection;
    private bool preview;
    private static readonly Typeface Face = new("Segoe UI");

    public SelectionSurface(BitmapSource image, PixelRect display)
    {
        this.image = image;
        this.display = display;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        SnapsToDevicePixels = true;
    }

    public void Replace(BitmapSource value)
    {
        image = value;
        InvalidateVisual();
    }

    public void Update(PixelRect region, bool preview = false)
    {
        if (selection == region && this.preview == preview)
            return;

        selection = region;
        this.preview = preview;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        Rect full = new(RenderSize);
        drawing.DrawImage(image, full);
        if (display.Intersect(selection).IsEmpty)
        {
            drawing.DrawRectangle(Shade, null, full);
            return;
        }

        Rect opening = DisplayProjection.ToLocalDips(display, selection, VisualTreeHelper.GetDpi(this));
        drawing.DrawGeometry(Shade, null,
            new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(opening)));
        drawing.DrawRectangle(null, Outline, opening);
        var dpi = VisualTreeHelper.GetDpi(this);
        if (!preview)
        {
            foreach (var pixel in SelectionTools.Grips(selection))
            {
                if (!display.Contains(pixel))
                    continue;
                Point center = new((pixel.X - display.X + .5) / dpi.DpiScaleX,
                    (pixel.Y - display.Y + .5) / dpi.DpiScaleY);
                drawing.DrawEllipse(Brushes.White, Outline, center, 3, 3);
            }
        }

        var label = new FormattedText($"{selection.Width} × {selection.Height} px",
            System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Face, 12, Brushes.White, dpi.PixelsPerDip);
        double width = label.Width + 16, height = label.Height + 8;
        double x = System.Math.Clamp(opening.Left, 0, System.Math.Max(0, full.Width - width));
        double y = opening.Top >= height + 7 ? opening.Top - height - 7 :
            opening.Bottom + height + 7 <= full.Height ? opening.Bottom + 7 : 7;
        drawing.DrawRoundedRectangle(Outline.Brush, null, new Rect(x, y, width, height), 5, 5);
        drawing.DrawText(label, new Point(x + 8, y + 4));
    }

    private static Brush CreateShade()
    {
        var shade = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
        shade.Freeze();
        return shade;
    }

    private static Pen CreateOutline()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(40, 100, 71)), 2);
        pen.Freeze();
        return pen;
    }
}
