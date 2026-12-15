using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class SelectionSurface : FrameworkElement
{
    private static readonly Brush Shade = CreateShade();
    internal Pen Outline { get; }
    private readonly Pen grip, outer, inner;
    private readonly Brush labelInk;
    private BitmapSource image;
    private readonly PixelRect display;
    private PixelRect selection;
    private bool preview;
    private FormattedText? cachedLabel;
    private (int Width, int Height, double Dpi) labelKey;
    private static readonly Typeface Face = new("Segoe UI");

    public SelectionSurface(BitmapSource image, PixelRect display, CapturePreferences? preferences = null)
    {
        preferences ??= new();
        var color = (Color)ColorConverter.ConvertFromString(preferences.SelectionBorderColor);
        var brush = new SolidColorBrush(color);
        Outline = new Pen(brush, preferences.SelectionBorderWidth);
        Outline.Freeze();
        grip = new Pen(brush, 2);
        grip.Freeze();
        outer = new Pen(Brushes.White, Outline.Thickness + 4);
        inner = new Pen(Brushes.Black, Outline.Thickness + 2);
        outer.Freeze();
        inner.Freeze();
        labelInk = color.ScR * .2126 + color.ScG * .7152 + color.ScB * .0722 > .179 ? Brushes.Black : Brushes.White;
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
        var dpi = VisualTreeHelper.GetDpi(this);
        // Use the same physical origin and scale as the crop, even during toolbar re-layout.
        Rect full = new(0, 0, display.Width / dpi.DpiScaleX, display.Height / dpi.DpiScaleY);
        drawing.DrawImage(image, full);
        if (display.Intersect(selection).IsEmpty)
        {
            drawing.DrawRectangle(Shade, null, full);
            return;
        }

        Rect opening = DisplayProjection.ToLocalDips(display, selection, dpi);
        // Four non-overlapping bands avoid a geometry boolean operation on every drag frame.
        if (opening.Top > 0)
            drawing.DrawRectangle(Shade, null, new Rect(0, 0, full.Width, opening.Top));
        if (opening.Bottom < full.Height)
            drawing.DrawRectangle(Shade, null, new Rect(0, opening.Bottom, full.Width, full.Height - opening.Bottom));
        if (opening.Left > 0)
            drawing.DrawRectangle(Shade, null, new Rect(0, opening.Top, opening.Left, opening.Height));
        if (opening.Right < full.Width)
            drawing.DrawRectangle(Shade, null, new Rect(opening.Right, opening.Top, full.Width - opening.Right, opening.Height));
        // Keep a contrast keyline and the entire selection pen inside the desktop at screen edges.
        double inset = System.Math.Min(Outline.Thickness / 2, System.Math.Min(opening.Width, opening.Height) / 3);
        // Project the original edges rather than drawing a false boundary at monitor seams.
        Rect edge = new((selection.X - display.X) / dpi.DpiScaleX, (selection.Y - display.Y) / dpi.DpiScaleY,
            selection.Width / dpi.DpiScaleX, selection.Height / dpi.DpiScaleY);
        edge.Inflate(-inset, -inset);
        drawing.DrawRectangle(null, outer, edge);
        drawing.DrawRectangle(null, inner, edge);
        drawing.DrawRectangle(null, Outline, edge);
        if (!preview)
        {
            foreach (var pixel in SelectionTools.Grips(selection))
            {
                if (!display.Contains(pixel))
                    continue;
                Point center = new((pixel.X - display.X + .5) / dpi.DpiScaleX,
                    (pixel.Y - display.Y + .5) / dpi.DpiScaleY);
                drawing.DrawEllipse(Brushes.White, grip, center, 3, 3);
            }
        }

        var key = (selection.Width, selection.Height, dpi.PixelsPerDip);
        if (cachedLabel == null || key != labelKey)
        {
            cachedLabel = new FormattedText($"{selection.Width} × {selection.Height} px",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Face, 12, labelInk, dpi.PixelsPerDip);
            labelKey = key;
        }
        var label = cachedLabel;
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
}
