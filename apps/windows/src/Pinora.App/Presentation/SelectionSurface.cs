using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class SelectionSurface : FrameworkElement
{
    private static readonly Brush Shade = CreateShade();
    internal Pen Outline { get; }
    private Pen? stroke;
    private readonly Brush labelInk;
    private BitmapSource image;
    private readonly PixelRect display;
    private PixelRect selection;
    private bool preview;
    private FormattedText? cachedLabel;
    private (int Width, int Height, double Dpi, bool HighContrast) labelKey;
    private DipRect toolbar;
    private static readonly Typeface Face = new("Segoe UI");

    public SelectionSurface(BitmapSource image, PixelRect display, CapturePreferences? preferences = null)
    {
        preferences ??= new();
        var color = (Color)ColorConverter.ConvertFromString(preferences.SelectionBorderColor);
        var brush = new SolidColorBrush(color);
        Outline = new Pen(brush, preferences.SelectionBorderWidth);
        Outline.Freeze();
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
        // Physical pixels, including on negative-origin displays with fractional DPI.
        if (stroke == null || stroke.Thickness != Outline.Thickness / dpi.DpiScaleX)
        {
            stroke = new Pen(Outline.Brush, Outline.Thickness / dpi.DpiScaleX);
            stroke.Freeze();
        }
        var edge = DisplayProjection.Outline(display, selection, dpi, stroke.Thickness);
        drawing.DrawRectangle(null, stroke, edge);
        if (!preview)
        {
            foreach (var pixel in SelectionTools.Grips(selection))
            {
                if (!display.Contains(pixel))
                    continue;
                Point center = new((pixel.X - display.X + .5) / dpi.DpiScaleX,
                    (pixel.Y - display.Y + .5) / dpi.DpiScaleY);
                drawing.DrawEllipse(Brushes.White, stroke, center, 3, 3);
            }
        }

        var rect = LabelBounds(dpi);
        bool highContrast = SystemParameters.HighContrast;
        var background = highContrast ? SystemColors.WindowBrush : Outline.Brush;
        var border = highContrast ? new Pen(SystemColors.WindowTextBrush, 1) : null;
        drawing.DrawRoundedRectangle(background, border, new Rect(rect.X, rect.Y, rect.Width, rect.Height), 5, 5);
        drawing.DrawText(cachedLabel!, new Point(rect.X + 8, rect.Y + 4));
    }

    private DipRect LabelSize(DpiScale dpi)
    {
        var key = (selection.Width, selection.Height, dpi.PixelsPerDip, SystemParameters.HighContrast);
        if (cachedLabel == null || key != labelKey)
        {
            cachedLabel = new FormattedText($"{selection.Width} × {selection.Height} px",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Face, 12, SystemParameters.HighContrast ? SystemColors.WindowTextBrush : labelInk, dpi.PixelsPerDip);
            labelKey = key;
        }
        return new DipRect(0, 0, cachedLabel.Width + 16, cachedLabel.Height + 8);
    }

    internal double LabelHeight(DpiScale dpi) => LabelSize(dpi).Height;

    internal DipRect LabelBounds(DpiScale dpi)
    {
        DipRect visible = CaptureChromeLayout.Project(display, selection, dpi.DpiScaleX, dpi.DpiScaleY);
        if (visible.IsEmpty) return default;
        DipRect viewport = new(0, 0, display.Width / dpi.DpiScaleX, display.Height / dpi.DpiScaleY);
        return CaptureChromeLayout.Label(viewport, visible, LabelSize(dpi), toolbar);
    }

    internal void ReserveToolbar(DipRect bounds)
    {
        if (toolbar == bounds) return;
        toolbar = bounds;
        InvalidateVisual();
    }

    private static Brush CreateShade()
    {
        var shade = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
        shade.Freeze();
        return shade;
    }
}
