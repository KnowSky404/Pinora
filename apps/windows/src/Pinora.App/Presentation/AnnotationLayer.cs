using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal enum MarkTool { Arrow, Rectangle, Ellipse, Line, Pencil, Highlight, Text, Number, Redact, Eraser, Mosaic, Blur, Magnify, AreaBrush }
internal enum LinePattern { Solid, Dashed, Dotted }

internal sealed class AnnotationLayer(BitmapSource source)
{
    private sealed record Mark(DrawingGroup Drawing, int Number, int EffectPixels = 0, string Series = "", Geometry? Replace = null);
    private sealed record Change(Mark Mark, int Index, bool Added);
    private readonly List<Mark> marks = [];
    private readonly LinkedList<Change> undo = new();
    private readonly Stack<Change> redo = new();

    internal string Series { get; set; } = "";
    internal int NextNumber => marks.Where(mark => mark.Series == Series).Select(mark => mark.Number).DefaultIfEmpty(0).Max() + 1;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;

    public DrawingGroup Create(MarkTool tool, List<Point> points, Brush color, double width, string text,
        LinePattern pattern = LinePattern.Solid, bool ellipse = false, double angle = 0)
    {
        Point start = points[0];
        Point end = points[^1];
        Rect area = new(start, end);
        var pen = new Pen(color, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (pattern != LinePattern.Solid)
        {
            pen.DashCap = PenLineCap.Round;
            pen.DashStyle = pattern == LinePattern.Dashed ? new DashStyle([4, 3], 0)
                : new DashStyle([0.02, Math.Max(3, width * 2) / width], 0);
        }
        DrawingGroup drawing = new();
        using (DrawingContext context = drawing.Open())
        {
            switch (tool)
            {
                case MarkTool.Blur:
                case MarkTool.Mosaic:
                    // Only an outline during drag. Pixels are sampled after mouse-up.
                    var outline = new Pen(Brushes.DeepSkyBlue, 2) { DashStyle = DashStyles.Dash };
                    if (ellipse)
                        context.DrawEllipse(null, outline, area.Location + new Vector(area.Width / 2, area.Height / 2),
                            area.Width / 2, area.Height / 2);
                    else
                        context.DrawRectangle(null, outline, area);
                    break;
                case MarkTool.Magnify:
                    context.DrawRectangle(null, new Pen(Brushes.DeepSkyBlue, 2), area);
                    break;
                case MarkTool.Redact:
                    context.DrawRectangle(Brushes.Black, null, PixelBounds(area));
                    break;
                case MarkTool.Rectangle:
                    context.DrawRectangle(null, pen, area);
                    break;
                case MarkTool.Ellipse:
                    context.DrawEllipse(null, pen, area.Location + new Vector(area.Width / 2, area.Height / 2),
                        area.Width / 2, area.Height / 2);
                    break;
                case MarkTool.Line:
                case MarkTool.Arrow:
                    context.DrawLine(pen, start, end);
                    Vector direction = end - start;
                    if (tool == MarkTool.Arrow && direction.Length > 0)
                    {
                        direction *= Math.Min(direction.Length, 5 * width) / direction.Length;
                        Vector normal = new(-direction.Y / 2, direction.X / 2);
                        context.DrawLine(pen, end, end - direction + normal);
                        context.DrawLine(pen, end, end - direction - normal);
                    }
                    break;
                case MarkTool.AreaBrush:
                    var pathFill = new StreamGeometry();
                    using (var trace = pathFill.Open())
                    {
                        trace.BeginFigure(start, true, true);
                        trace.PolyLineTo(points, true, false);
                    }
                    context.DrawGeometry(color, null, pathFill);
                    break;
                case MarkTool.Pencil:
                case MarkTool.Highlight:
                    if (tool == MarkTool.Highlight)
                    {
                        drawing.Opacity = 0.4;
                        pen.Thickness *= 5;
                    }
                    if (points.Count == 1)
                        context.DrawEllipse(color, null, start, pen.Thickness / 2, pen.Thickness / 2);
                    else
                    {
                        var path = new StreamGeometry();
                        using (var geometry = path.Open())
                        {
                            geometry.BeginFigure(start, false, false);
                            geometry.PolyLineTo(points, true, true);
                        }
                        context.DrawGeometry(null, pen, path);
                    }
                    break;
                case MarkTool.Text:
                    context.DrawText(Label(text, color, 12 + width * 4), start);
                    break;
                case MarkTool.Number:
                    int number = NextNumber;
                    var label = Label(Series + number.ToString(CultureInfo.InvariantCulture), Brushes.White, 14 + width);
                    double radius = Math.Max(label.Width, label.Height) / 2 + 4;
                    context.DrawEllipse(color, null, start, radius, radius);
                    context.DrawText(label, start - new Vector(label.Width / 2, label.Height / 2));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(tool));
            }
        }
        if (angle != 0 && !drawing.Bounds.IsEmpty &&
            tool is not (MarkTool.Redact or MarkTool.Mosaic or MarkTool.Blur or MarkTool.Magnify))
        {
            var bounds = drawing.Bounds;
            drawing.Transform = new RotateTransform(angle, bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        }
        drawing.Freeze();
        return drawing;
    }

    private static FormattedText Label(string value, Brush brush, double size) =>
        new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, 1);

    public void Add(MarkTool tool, DrawingGroup drawing)
    {
        if (tool is MarkTool.Mosaic or MarkTool.Blur or MarkTool.Magnify)
            throw new InvalidOperationException("Apply the effect before adding a mark.");
        if (marks.Count >= 512)
            throw new InvalidOperationException("Annotation limit reached. Remove a mark before adding another.");
        var mark = new Mark(drawing, tool == MarkTool.Number ? NextNumber : 0, Series: Series);
        Change change = new(mark, marks.Count, true);
        Apply(change, true);
        redo.Clear();
    }

    public void Erase(Point point)
    {
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawDrawing(marks[i].Drawing);
            if (VisualTreeHelper.HitTest(visual, point) == null)
                continue;

            // Later pixel patches contain the previous appearance of overlapping marks.
            if (marks.Skip(i + 1).Any(m => m.EffectPixels > 0 && m.Drawing.Bounds.IntersectsWith(marks[i].Drawing.Bounds)))
                throw new InvalidOperationException("Remove the overlapping pixel effect first.");

            Apply(new Change(marks[i], i, false), true);
            redo.Clear();
            return;
        }
    }

    public void Undo()
    {
        if (undo.Last is { } last)
        {
            undo.RemoveLast();
            Apply(last.Value, false);
        }
    }

    public void Redo()
    {
        if (redo.TryPop(out var change))
            Apply(change, true);
    }

    private void Apply(Change change, bool forward)
    {
        if (change.Added == forward)
            marks.Insert(change.Index, change.Mark);
        else
            marks.RemoveAt(change.Index);
        if (forward)
        {
            undo.AddLast(change);
            if (undo.Count > 512)
                undo.RemoveFirst();
        }
        else
            redo.Push(change);
    }

    public void Draw(DrawingContext context)
    {
        // A translucent patch replaces its sampled area. Drawing it over the source would double the alpha.
        foreach (var mark in marks.AsEnumerable().Reverse())
            if (mark.Replace != null)
                context.PushClip(mark.Replace);
        context.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
        foreach (Mark mark in marks)
        {
            if (mark.Replace != null)
                context.Pop();
            context.DrawDrawing(mark.Drawing);
        }
    }

    private static Rect PixelBounds(Rect area) => new(new Point(Math.Floor(area.Left), Math.Floor(area.Top)),
        new Point(Math.Ceiling(area.Right), Math.Ceiling(area.Bottom)));

    public async Task ApplyEffect(MarkTool tool, Rect area, int size, bool ellipse, CancellationToken token)
    {
        var kind = tool switch
        {
            MarkTool.Mosaic => EffectKind.Mosaic,
            MarkTool.Blur => EffectKind.Blur,
            MarkTool.Magnify => (EffectKind?)null,
            _ => throw new ArgumentOutOfRangeException(nameof(tool))
        };
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
            return;
        var box = Rect.Intersect(PixelBounds(area), new Rect(0, 0, source.PixelWidth, source.PixelHeight));
        if (box.IsEmpty || box.Width <= 0 || box.Height <= 0)
            return;
        if (box.Width * box.Height > RegionEffect.MaxPixels || box.Width > 16384 || box.Height > 16384)
            throw new InvalidOperationException("Effect too large. Use a smaller region (up to 16 MP).");
        int count = (int)(box.Width * box.Height);
        if (marks.Count >= 512 || marks.Sum(m => m.EffectPixels) + count > 24_000_000)
            throw new InvalidOperationException("Effect limit reached. Remove a mark or use a smaller region.");

        Rect sample = box;
        if (tool == MarkTool.Magnify)
        {
            double factor = Math.Clamp(size, 2, 8);
            double width = Math.Max(1, Math.Round(box.Width / factor));
            double height = Math.Max(1, Math.Round(box.Height / factor));
            sample = new Rect(box.X + Math.Floor((box.Width - width) / 2), box.Y + Math.Floor((box.Height - height) / 2),
                width, height);
        }
        var patch = await RenderAsync(sample, kind, size, token);
        token.ThrowIfCancellationRequested();
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            if (ellipse)
                context.PushClip(new EllipseGeometry(box));
            context.DrawImage(patch, box);
            if (ellipse)
                context.Pop();
        }
        drawing.Freeze();
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, source.PixelWidth, source.PixelHeight)),
            ellipse ? new EllipseGeometry(box) : new RectangleGeometry(box));
        outside.Freeze();
        var mark = new Mark(drawing, 0, count, Replace: outside);
        Apply(new Change(mark, marks.Count, true), true);
        redo.Clear();
        // Erased patches retained for undo share the live pixel budget.
        while (undo.Count > 0 && marks.Concat(undo.Select(change => change.Mark))
                   .Distinct().Sum(m => (long)m.EffectPixels) > 24_000_000)
            undo.RemoveFirst();
    }

    public Task<BitmapSource> FlattenAsync(CancellationToken token) =>
        marks.Count == 0 ? Task.FromResult(source) :
            RenderAsync(new Rect(0, 0, source.PixelWidth, source.PixelHeight), null, 0, token);

    private Task<BitmapSource> RenderAsync(Rect box, EffectKind? effect, int size, CancellationToken token)
    {
        int width = (int)box.Width, height = (int)box.Height;
        // Snapshot immutable drawings on the UI thread, then rasterize at physical resolution.
        var snapshot = new DrawingGroup();
        using (var context = snapshot.Open())
            Draw(context);
        snapshot.Freeze();
        var completion = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.PushTransform(new TranslateTransform(-box.X, -box.Y));
                    context.DrawDrawing(snapshot);
                    context.Pop();
                }
                var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                result.Render(visual);
                token.ThrowIfCancellationRequested();
                BitmapSource output = result;
                if (effect.HasValue)
                {
                    var pixels = new byte[width * height * 4];
                    result.CopyPixels(pixels, width * 4, 0);
                    RegionEffect.Apply(pixels, width, height, effect.Value, size, token);
                    output = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
                }
                output.Freeze();
                completion.SetResult(output);
            }
            catch (OperationCanceledException)
            {
                completion.SetCanceled(token);
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
