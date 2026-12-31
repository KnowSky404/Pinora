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
    private string? guidance;
    private readonly record struct Label(string Text, FormattedText Glyphs)
    {
        internal DipRect Size => new(0, 0, Glyphs.Width + 16, Glyphs.Height + 8);
    }
    private Label dimensions;
    private Label? guided;
    private (int Width, int Height, double Dpi, bool HighContrast, double Room, string? Guidance) labelKey;
    private DipRect toolbar;
    private DipRect notice;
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

    internal bool Previewing => preview && !display.Intersect(selection).IsEmpty;

    internal void SetGuidance(string? text)
    {
        if (guidance == text) return;
        guidance = text;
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

        var (rect, label) = LayoutLabel(dpi);
        if (rect.IsEmpty) return;
        bool highContrast = SystemParameters.HighContrast;
        var background = highContrast ? SystemColors.WindowBrush : Outline.Brush;
        var border = highContrast ? new Pen(SystemColors.WindowTextBrush, 1) : null;
        drawing.DrawRoundedRectangle(background, border, new Rect(rect.X, rect.Y, rect.Width, rect.Height), 5, 5);
        drawing.DrawText(label.Glyphs, new Point(rect.X + 8, rect.Y + 4));
    }

    private DipRect Viewport(DpiScale dpi)
    {
        double width = display.Width / dpi.DpiScaleX, height = display.Height / dpi.DpiScaleY;
        return new(0, 0, ActualWidth > 0 ? System.Math.Min(width, ActualWidth) : width,
            ActualHeight > 0 ? System.Math.Min(height, ActualHeight) : height);
    }

    private void MeasureLabel(DpiScale dpi, double room, string? hint)
    {
        bool contrast = SystemParameters.HighContrast;
        var key = (selection.Width, selection.Height, dpi.PixelsPerDip, contrast, room, hint);
        if (key == labelKey) return;

        Label Measure(string text) => new(text, new FormattedText(text,
            System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Face, 12, contrast ? SystemColors.WindowTextBrush : labelInk, dpi.PixelsPerDip));

        string size = $"{selection.Width} × {selection.Height} px";
        dimensions = Measure(size);
        guided = null;
        if (dimensions.Size.Width > room && room > 16)
            dimensions.Glyphs.SetFontSize(12 * (room - 16) / dimensions.Glyphs.Width);
        else if (hint != null)
        {
            var candidate = Measure($"{size}   ·   {hint}");
            if (candidate.Size.Width <= room) guided = candidate;
        }
        labelKey = key;
    }

    internal double LabelHeight(DpiScale dpi, string? hint = null)
    {
        MeasureLabel(dpi, Viewport(dpi).Width, hint);
        return (guided ?? dimensions).Size.Height;
    }

    private (DipRect Bounds, Label Label) LayoutLabel(DpiScale dpi)
    {
        DipRect visible = CaptureChromeLayout.Project(display, selection, dpi.DpiScaleX, dpi.DpiScaleY);
        if (visible.IsEmpty) return default;
        var viewport = Viewport(dpi);
        MeasureLabel(dpi, viewport.Width, guidance);
        if (guided is { } candidate)
        {
            var bounds = CaptureChromeLayout.Label(viewport, visible, candidate.Size, toolbar, notice);
            if (!bounds.Intersects(toolbar) && !bounds.Intersects(notice) && bounds.Height >= candidate.Size.Height)
                return (bounds, candidate);
        }
        return (CaptureChromeLayout.Label(viewport, visible, dimensions.Size, toolbar, notice), dimensions);
    }

    internal DipRect LabelBounds(DpiScale dpi) => LayoutLabel(dpi).Bounds;
    internal string LabelText(DpiScale dpi) => LayoutLabel(dpi).Label.Text ?? "";

    internal void ReserveToolbar(DipRect bounds)
    {
        if (toolbar == bounds) return;
        toolbar = bounds;
        InvalidateVisual();
    }

    internal void ReserveNotice(DipRect bounds)
    {
        if (notice == bounds) return;
        notice = bounds;
        InvalidateVisual();
    }

    private static Brush CreateShade()
    {
        var shade = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
        shade.Freeze();
        return shade;
    }
}
