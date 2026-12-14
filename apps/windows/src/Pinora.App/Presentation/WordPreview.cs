using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class WordPreview(BitmapSource image) : FrameworkElement
{
    private IReadOnlyList<TextFragment> words = [];
    private Point? origin;
    private PixelRect? pending;
    public PixelRect? Selection { get; private set; }
    public event Action? SelectionChanged;

    public void SetWords(IReadOnlyList<TextFragment> result)
    {
        words = result;
        Cursor = words.Count > 0 ? Cursors.Cross : Cursors.Arrow;
        ToolTip = null;
        Select(null);
    }

    internal void Select(PixelRect? area)
    {
        CancelDrag();
        Selection = area;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    private void CancelDrag()
    {
        origin = null;
        pending = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (origin != null) CancelDrag();
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawImage(image, new Rect(RenderSize));
        double width = Math.Max(1, Math.Max(image.PixelWidth, image.PixelHeight) / 800d);
        var normal = new Pen(Brushes.DeepSkyBlue, width);
        var selected = new Pen(Brushes.SeaGreen, width * 1.6);
        var shade = new SolidColorBrush(Color.FromArgb(70, 68, 211, 135));
        var area = pending ?? Selection;
        foreach (var word in words)
        {
            var r = word.Bounds;
            bool hit = area.HasValue && RecognitionText.Includes(area.Value, r);
            context.DrawRectangle(hit ? shade : null, hit ? selected : normal, new Rect(r.X, r.Y, r.Width, r.Height));
        }
        if (pending is { } box)
            context.DrawRectangle(null, selected, new Rect(box.X, box.Y, box.Width, box.Height));
    }

    private PixelPoint Pixel(Point point) => new(Math.Clamp((int)point.X, 0, image.PixelWidth - 1),
        Math.Clamp((int)point.Y, 0, image.PixelHeight - 1));

    private PixelRect Drag(Point start, Point end)
    {
        var from = Pixel(start);
        var delta = end - start;
        if (Window.GetWindow(this) is { } parent)
            delta = TranslatePoint(end, parent) - TranslatePoint(start, parent);
        return PixelRect.FromPointerDrag(from, delta.Length < 3 ? from : Pixel(end));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (words.Count == 0 || !CaptureMouse()) return;
        ToolTip = null;
        origin = e.GetPosition(this);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (origin is not { } start) return;
        Select(Drag(start, e.GetPosition(this)));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        if (origin is { } start)
        {
            pending = Drag(start, point);
            InvalidateVisual();
            return;
        }
        var pixel = Pixel(point);
        foreach (var word in words)
            if (word.Bounds.Contains(pixel))
            {
                ToolTip = word.Text;
                return;
            }
        ToolTip = null;
    }
}
