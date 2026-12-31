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

internal enum MarkTool { Arrow, Rectangle, Ellipse, Line, Pencil, Highlight, Text, Number, Redact, Eraser, Mosaic, Blur, Magnify, AreaBrush, Select, Polyline }
internal enum LinePattern { Solid, Dashed, Dotted }

internal sealed class AnnotationLayer(BitmapSource source)
{
    internal const string DefaultFont = "Microsoft YaHei";
    internal sealed record Style(Brush Color, double Width, string Text, LinePattern Pattern, double Angle,
        string FontName = DefaultFont);
    internal sealed record Mark(MarkTool Tool, DrawingGroup Drawing, Point[] Points, Style? Appearance,
        int Number = 0, string Series = "", int EffectPixels = 0, Geometry? Replace = null, int Size = 0, bool Ellipse = false)
    {
        public Rect Bounds => Drawing.Bounds;
        internal Point Handle(int index) => Drawing.Transform?.Transform(Points[index]) ?? Points[index];
        internal bool HasHandles => Appearance != null && (Tool == MarkTool.Polyline ||
            Points.Length == 2 && Tool is MarkTool.Line or MarkTool.Arrow or MarkTool.Rectangle or MarkTool.Ellipse or MarkTool.Redact);
    }

    // A replacement keeps the original stacking position and is a single undo step.
    private sealed record Change(int Index, Mark? Before, Mark? After);
    private readonly List<Mark> marks = [];
    private readonly LinkedList<Change> undo = new();
    private readonly Stack<Change> redo = new();

    internal AnnotationLayer DraftCopy()
    {
        var draft = new AnnotationLayer(source) { Series = Series };
        draft.marks.AddRange(marks);
        return draft;
    }

    internal string Series { get; set; } = "";
    internal int NextNumber => marks.Where(mark => mark.Series == Series).Select(mark => mark.Number).DefaultIfEmpty(0).Max() + 1;
    internal bool CanAdd => marks.Count < 512;
    internal bool HasMarks => marks.Count != 0;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;

    public Mark Create(MarkTool tool, List<Point> points, Brush color, double width, string text,
        LinePattern pattern = LinePattern.Solid, bool ellipse = false, double angle = 0, string fontName = DefaultFont)
    {
        int number = tool == MarkTool.Number ? NextNumber : 0;
        bool label = tool is MarkTool.Text or MarkTool.Number;
        var style = new Style(color, width, label ? text : "", pattern, tool == MarkTool.Redact ? 0 : angle,
            label ? fontName : DefaultFont);
        return Build(tool, points.ToArray(), style, number, number == 0 ? "" : Series, ellipse);
    }

    private Mark Build(MarkTool tool, Point[] points, Style style, int number, string series, bool ellipse = false)
    {
        var (color, width, text, pattern, angle, fontName) = style;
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
                case MarkTool.Polyline:
                case MarkTool.Pencil:
                case MarkTool.Highlight:
                    if (tool == MarkTool.Highlight)
                    {
                        drawing.Opacity = 0.4;
                        pen.Thickness = HighlightSize(width);
                    }
                    if (points.Length == 1)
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
                    context.DrawText(Label(text, color, TextSize(width), fontName), start);
                    break;
                case MarkTool.Number:
                    var label = Label(series + number.ToString(CultureInfo.InvariantCulture), Brushes.White,
                        NumberSize(width), fontName);
                    double radius = Math.Max(label.Width, label.Height) / 2 + 4;
                    if (!string.IsNullOrWhiteSpace(text))
                        DrawDescription(context, start, radius, style);
                    context.DrawEllipse(color, null, start, radius, radius);
                    // Keep the fitted caption horizontal and the badge centered on the click.
                    if (angle != 0) context.PushTransform(new RotateTransform(angle, start.X, start.Y));
                    context.DrawText(label, start - new Vector(label.Width / 2, label.Height / 2));
                    if (angle != 0) context.Pop();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(tool));
            }
        }
        if (angle != 0 && !drawing.Bounds.IsEmpty &&
            tool is not (MarkTool.Number or MarkTool.Redact or MarkTool.Mosaic or MarkTool.Blur or MarkTool.Magnify))
        {
            var bounds = drawing.Bounds;
            drawing.Transform = new RotateTransform(angle, bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        }
        drawing.Freeze();
        return new Mark(tool, drawing, points, style, number, series);
    }

    internal static double HighlightSize(double width) => 5 * width;
    internal static double NumberSize(double width) => 14 + width;
    internal static double CaptionSize(double width) => 13 + width;
    internal static double TextSize(double width) => 12 + width * 4;

    // Move a new label only as far as needed to keep the glyphs on the image.
    // The step is fitted before its optional caption is added.
    internal Mark FitLabel(Mark mark)
    {
        var box = mark.Bounds;
        if (box.IsEmpty) return mark;
        Vector shift = new(
            Math.Clamp(box.X, 0, Math.Max(0, source.PixelWidth - box.Width)) - box.X,
            Math.Clamp(box.Y, 0, Math.Max(0, source.PixelHeight - box.Height)) - box.Y);
        return shift == default ? mark : Build(mark.Tool, [mark.Points[0] + shift], mark.Appearance!, mark.Number, mark.Series);
    }

    private void DrawDescription(DrawingContext context, Point center, double radius, Style style)
    {
        var caption = Label(style.Text, Brushes.Black, CaptionSize(style.Width), style.FontName);
        const double gap = 16;
        double w = Math.Min(source.PixelWidth, Math.Min(320, caption.Width + 16));
        if (w < 24) return;
        caption.MaxTextWidth = w - 14;
        caption.Trimming = TextTrimming.CharacterEllipsis;
        caption.MaxLineCount = 4;
        double h = caption.Height + 8;
        if (h > source.PixelHeight) return;
        double right = center.X + radius + gap, left = center.X - radius - gap - w;
        double x = right + w <= source.PixelWidth ? right : left >= 0 ? left : center.X - w / 2;
        double y = center.Y - h / 2;
        if (right + w > source.PixelWidth && left < 0)
        {
            y = center.Y + radius + gap;
            if (y + h > source.PixelHeight) y = center.Y - radius - gap - h;
            if (y < 0) return;
        }
        var box = new Rect(Math.Clamp(x, 0, source.PixelWidth - w), Math.Clamp(y, 0, source.PixelHeight - h), w, h);
        var line = new Pen(style.Color, 2);
        context.DrawLine(line, center, new Point(box.X + w / 2, box.Y + h / 2));
        context.DrawRoundedRectangle(Brushes.White, line, box, 5, 5);
        context.DrawText(caption, new Point(box.X + 7, box.Y + 4));
    }

    private static FormattedText Label(string value, Brush brush, double size, string fontName) =>
        new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(fontName), size, brush, 1);

    public void Add(MarkTool tool, Mark mark)
    {
        if (mark.Tool != tool || tool is MarkTool.Mosaic or MarkTool.Blur or MarkTool.Magnify)
            throw new InvalidOperationException(Ui.ApplyTheEffectBeforeAddingA);
        if (!CanAdd)
            throw new InvalidOperationException(Ui.AnnotationLimitReachedRemoveAMark);
        Commit(new Change(marks.Count, null, mark));
    }

    // Only frozen drawings can cross threads. Their hit visuals belong to the creating
    // dispatcher, even when an async edit resumes on a different thread.
    [ThreadStatic]
    private static System.Runtime.CompilerServices.ConditionalWeakTable<DrawingGroup, DrawingVisual>? hitVisuals;

    internal Mark? Hit(Point point, double tolerance = 0)
    {
        var probe = new Rect(point.X - tolerance, point.Y - tolerance, tolerance * 2, tolerance * 2);
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            var mark = marks[i];
            if (!mark.Bounds.IntersectsWith(probe)) continue;
            if (mark.Tool == MarkTool.Text && mark.Bounds.Contains(point)) return mark;
            var visual = (hitVisuals ??= new()).GetValue(mark.Drawing, static drawing =>
            {
                var target = new DrawingVisual();
                using var context = target.RenderOpen();
                context.DrawDrawing(drawing);
                return target;
            });
            if (VisualTreeHelper.HitTest(visual, point) != null) return mark;
            if (tolerance <= 0) continue;
            bool hit = false;
            VisualTreeHelper.HitTest(visual, null, _ =>
            {
                hit = true;
                return HitTestResultBehavior.Stop;
            }, new GeometryHitTestParameters(new EllipseGeometry(point, tolerance, tolerance)));
            if (hit) return mark;
        }
        return null;
    }

    public void Erase(Point point)
    {
        if (Hit(point) is { } mark) ReplaceMark(mark, null);
    }

    internal Mark Restyle(Mark original, Style style)
    {
        if (original.Appearance == null || original.Tool == MarkTool.Redact || style == original.Appearance)
            return original;
        if (original.Tool == MarkTool.Text && string.IsNullOrWhiteSpace(style.Text))
            throw new InvalidOperationException(Ui.EmptyAnnotation);
        return Build(original.Tool, original.Points, style, original.Number, original.Series);
    }

    // Keep existing clipped margins, but never push a mark farther out of the frame.
    internal Vector Constrain(Mark mark, Vector delta)
    {
        var bounds = mark.Bounds;
        return new Vector(
            Math.Clamp(Math.Round(delta.X), Math.Min(0, Math.Ceiling(-bounds.Left)), Math.Max(0, Math.Floor(source.PixelWidth - bounds.Right))),
            Math.Clamp(Math.Round(delta.Y), Math.Min(0, Math.Ceiling(-bounds.Top)), Math.Max(0, Math.Floor(source.PixelHeight - bounds.Bottom))));
    }

    internal Mark Resize(Mark mark, int endpoint, Point point)
    {
        if (!mark.HasHandles || endpoint < 0 || endpoint >= mark.Points.Length) return mark;
        point = new Point(Math.Clamp(point.X, 0, source.PixelWidth), Math.Clamp(point.Y, 0, source.PixelHeight));
        if (point == mark.Handle(endpoint)) return mark;
        if (mark.Tool == MarkTool.Polyline)
        {
            var vertices = (Point[])mark.Points.Clone();
            var rotation = new RotateTransform(-mark.Appearance!.Angle);
            vertices[endpoint] += rotation.Value.Transform(point - mark.Handle(endpoint));
            int fixedIndex = endpoint == 0 ? 1 : 0;
            var rebuilt = Build(mark.Tool, vertices, mark.Appearance, 0, "");
            var drift = mark.Handle(fixedIndex) - rebuilt.Handle(fixedIndex);
            return Build(mark.Tool, vertices.Select(vertex => vertex + drift).ToArray(), mark.Appearance, 0, "");
        }
        // Convert the dragged vector to the unrotated drawing's local coordinates.
        var anchor = mark.Handle(1 - endpoint);
        var opposite = mark.Points[1 - endpoint];
        double angle = mark.Appearance!.Angle;
        if (angle != 0)
        {
            var local = new RotateTransform(-angle).Value.Transform(point - anchor);
            if (local.Length < .001 || mark.Tool is not (MarkTool.Line or MarkTool.Arrow) &&
                (Math.Abs(local.X) < .001 || Math.Abs(local.Y) < .001)) return mark;
            point = opposite + local;
        }
        if (point == mark.Points[endpoint] || point == opposite ||
            mark.Tool is not (MarkTool.Line or MarkTool.Arrow) && (point.X == opposite.X || point.Y == opposite.Y))
            return mark;
        var points = (Point[])mark.Points.Clone();
        points[endpoint] = point;
        var resized = Build(mark.Tool, points, mark.Appearance, mark.Number, mark.Series);
        if (angle == 0) return resized;
        // Rebuilding moves the rotation pivot, especially for asymmetric arrowheads.
        var offset = anchor - resized.Handle(1 - endpoint);
        return Build(mark.Tool, points.Select(p => p + offset).ToArray(), mark.Appearance, mark.Number, mark.Series);
    }

    internal Mark? NextLabel(Mark? selected, Rect visible)
    {
        int index = selected?.Tool is MarkTool.Text or MarkTool.Number
            ? marks.FindIndex(mark => ReferenceEquals(mark, selected)) : marks.Count;
        for (int remaining = marks.Count; remaining > 0; remaining--)
        {
            if (--index < 0) index = marks.Count - 1;
            var mark = marks[index];
            if (mark.Tool is not (MarkTool.Text or MarkTool.Number)) continue;
            var bounds = mark.Bounds;
            if (visible.Contains(bounds) && !Obscured(index, bounds)) return mark;
        }
        return null;
    }

    private bool Obscured(int index, Rect bounds)
    {
        for (int i = index + 1; i < marks.Count; i++)
        {
            var later = marks[i];
            if ((later.EffectPixels > 0 || later.Tool == MarkTool.Redact) && later.Bounds.IntersectsWith(bounds))
                return true;
        }
        return false;
    }

    internal Mark Duplicate(Mark mark)
    {
        if (mark.Appearance == null) throw new InvalidOperationException(Ui.FixedEffect);
        int index = marks.FindIndex(item => ReferenceEquals(item, mark));
        if (index < 0) throw new InvalidOperationException();
        if (Obscured(index, mark.Bounds))
            throw new InvalidOperationException(Ui.Chinese ? "无法创建被遮盖标注的副本。" : "Cannot duplicate an obscured annotation.");
        var delta = Constrain(mark, new(12, 12));
        if (delta == default) delta = Constrain(mark, new(-12, -12));
        int number = mark.Tool == MarkTool.Number
            ? marks.Where(m => m.Series == mark.Series).Select(m => m.Number).DefaultIfEmpty().Max() + 1 : 0;
        var copy = Build(mark.Tool, mark.Points.Select(p => p + delta).ToArray(), mark.Appearance, number, mark.Series);
        Add(mark.Tool, copy);
        return copy;
    }

    internal Mark Move(Mark mark, Vector delta)
    {
        if (mark.Appearance == null) throw new InvalidOperationException(Ui.FixedEffect);
        delta = Constrain(mark, delta);
        if (delta == default) return mark;
        return Build(mark.Tool, mark.Points.Select(p => p + delta).ToArray(), mark.Appearance, mark.Number, mark.Series);
    }

    internal void ReplaceMark(Mark original, Mark? replacement)
    {
        if (ReferenceEquals(original, replacement)) return;
        int index = marks.FindIndex(m => ReferenceEquals(m, original));
        if (index < 0) throw new InvalidOperationException();
        if (replacement != null && (original.EffectPixels > 0 || replacement.Tool != original.Tool))
            throw new InvalidOperationException(Ui.FixedEffect);

        // Later pixel patches already contain a snapshot of the previous appearance.
        if (marks.Skip(index + 1).Any(m => m.EffectPixels > 0 &&
            (m.Bounds.IntersectsWith(original.Bounds) || replacement != null && m.Bounds.IntersectsWith(replacement.Bounds))))
            throw new InvalidOperationException(Ui.RemoveTheOverlappingPixelEffectFirst);
        Commit(new Change(index, original, replacement));
    }

    private void Commit(Change change)
    {
        Apply(change, true);
        redo.Clear();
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
        if ((forward ? change.Before : change.After) != null)
            marks.RemoveAt(change.Index);
        if ((forward ? change.After : change.Before) is { } mark)
            marks.Insert(change.Index, mark);
        if (forward)
        {
            undo.AddLast(change);
            if (undo.Count > 512)
                undo.RemoveFirst();
        }
        else
            redo.Push(change);
    }

    public void Draw(DrawingContext context, Mark? selected = null, Mark? preview = null, Vector offset = default,
        int? before = null)
    {
        int end = before ?? marks.Count;
        // A translucent patch replaces its sampled area. Drawing it over the source would double the alpha.
        for (int i = end - 1; i >= 0; i--)
            if (marks[i].Replace is { } clip)
                context.PushClip(clip);
        context.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
        for (int i = 0; i < end; i++)
        {
            Mark mark = marks[i];
            if (mark.Replace != null)
                context.Pop();
            if (ReferenceEquals(mark, selected))
            {
                context.PushTransform(new TranslateTransform(offset.X, offset.Y));
                context.DrawDrawing((preview ?? mark).Drawing);
                context.Pop();
            }
            else
                context.DrawDrawing(mark.Drawing);
        }
    }

    private static Rect PixelBounds(Rect area) => new(new Point(Math.Floor(area.Left), Math.Floor(area.Top)),
        new Point(Math.Ceiling(area.Right), Math.Ceiling(area.Bottom)));

    public Task ApplyEffect(MarkTool tool, Rect area, int size, bool ellipse, CancellationToken token) =>
        RenderEffect(tool, area, size, ellipse, token, null);

    internal Task EditEffect(Mark mark, int size, bool ellipse, CancellationToken token) =>
        RenderEffect(mark.Tool, mark.Bounds, size, ellipse, token, mark);

    internal Task MoveLens(Mark mark, Vector delta, int size, bool ellipse, CancellationToken token)
    {
        if (mark.Tool != MarkTool.Magnify) throw new InvalidOperationException(Ui.FixedEffect);
        var box = mark.Bounds;
        box.Offset(Constrain(mark, delta));
        return RenderEffect(mark.Tool, box, size, ellipse, token, mark);
    }

    private async Task RenderEffect(MarkTool tool, Rect area, int size, bool ellipse, CancellationToken token, Mark? original)
    {
        token.ThrowIfCancellationRequested();
        int index = original == null ? marks.Count : marks.FindIndex(m => ReferenceEquals(m, original));
        if (index < 0 || original is { EffectPixels: 0 }) throw new InvalidOperationException(Ui.FixedEffect);
        if (original != null && marks.Skip(index + 1).Any(m => m.EffectPixels > 0 && (m.Bounds.IntersectsWith(area) || m.Bounds.IntersectsWith(original.Bounds))))
            throw new InvalidOperationException(Ui.RemoveTheOverlappingPixelEffectFirst);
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
            throw new InvalidOperationException(Ui.EffectTooLargeUseASmaller);
        int count = (int)(box.Width * box.Height);
        if ((original == null && !CanAdd) || marks.Sum(m => m.EffectPixels) - (original?.EffectPixels ?? 0) + count > 24_000_000)
            throw new InvalidOperationException(Ui.EffectLimitReachedRemoveAMark);

        Rect sample = box;
        if (tool == MarkTool.Magnify)
        {
            double factor = Math.Clamp(size, 2, 8);
            double width = Math.Max(1, Math.Round(box.Width / factor));
            double height = Math.Max(1, Math.Round(box.Height / factor));
            sample = new Rect(box.X + Math.Floor((box.Width - width) / 2), box.Y + Math.Floor((box.Height - height) / 2),
                width, height);
        }
        // Resample only the layers underneath. Never bake the old effect or later marks into its replacement.
        var snapshot = marks.ToArray();
        var patch = await RenderAsync(sample, kind, size, token, index);
        token.ThrowIfCancellationRequested();
        if (!marks.SequenceEqual(snapshot, ReferenceEqualityComparer.Instance)) throw new InvalidOperationException();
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
        var mark = new Mark(tool, drawing, [], null, EffectPixels: count, Replace: outside, Size: size, Ellipse: ellipse);
        Commit(new Change(index, original, mark));
        // Erased patches retained for undo share the live pixel budget.
        while (undo.Count > 0 && marks.Concat(undo.SelectMany(change => new[] { change.Before, change.After }).OfType<Mark>())
                   .Distinct().Sum(m => (long)m.EffectPixels) > 24_000_000)
            undo.RemoveFirst();
    }

    public Task<BitmapSource> FlattenAsync(CancellationToken token) =>
        marks.Count == 0 ? Task.FromResult(source) :
            RenderAsync(new Rect(0, 0, source.PixelWidth, source.PixelHeight), null, 0, token);

    private Task<BitmapSource> RenderAsync(Rect box, EffectKind? effect, int size, CancellationToken token, int? before = null)
    {
        int width = (int)box.Width, height = (int)box.Height;
        // Snapshot immutable drawings on the UI thread, then rasterize at physical resolution.
        var snapshot = new DrawingGroup();
        using (var context = snapshot.Open())
            Draw(context, before: before);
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
