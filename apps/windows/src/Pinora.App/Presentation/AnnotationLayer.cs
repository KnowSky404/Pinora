using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pinora.App.Presentation;

internal enum MarkTool { Arrow, Rectangle, Ellipse, Line, Pencil, Highlight, Text, Number, Redact, Eraser }

internal sealed class AnnotationLayer(BitmapSource source)
{
    private sealed record Mark(DrawingGroup Drawing, int Number);
    private sealed record Change(Mark Mark, int Index, bool Added);
    private readonly List<Mark> marks = [];
    private readonly LinkedList<Change> undo = new();
    private readonly Stack<Change> redo = new();

    internal int NextNumber => marks.Select(mark => mark.Number).DefaultIfEmpty(0).Max() + 1;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;

    public DrawingGroup Create(MarkTool tool, List<Point> points, Brush color, double width, string text)
    {
        Point start = points[0];
        Point end = points[^1];
        Rect area = new(start, end);
        var pen = new Pen(color, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        DrawingGroup drawing = new();
        using (DrawingContext context = drawing.Open())
        {
            switch (tool)
            {
                case MarkTool.Redact:
                    context.DrawRectangle(Brushes.Black, null, area);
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
                    var label = Label(number.ToString(CultureInfo.InvariantCulture), Brushes.White, 14 + width);
                    double radius = Math.Max(label.Width, label.Height) / 2 + 4;
                    context.DrawEllipse(color, null, start, radius, radius);
                    context.DrawText(label, start - new Vector(label.Width / 2, label.Height / 2));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(tool));
            }
        }
        drawing.Freeze();
        return drawing;
    }

    private static FormattedText Label(string value, Brush brush, double size) =>
        new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, 1);

    public void Add(MarkTool tool, DrawingGroup drawing)
    {
        if (marks.Count >= 512)
            throw new InvalidOperationException("Annotation limit reached. Remove a mark before adding another.");
        var mark = new Mark(drawing, tool == MarkTool.Number ? NextNumber : 0);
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
        context.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
        foreach (Mark mark in marks)
            context.DrawDrawing(mark.Drawing);
    }

    public Task<BitmapSource> FlattenAsync(CancellationToken token)
    {
        if (marks.Count == 0)
            return Task.FromResult(source);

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
                    context.DrawDrawing(snapshot);
                var result = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                result.Render(visual);
                result.Freeze();
                completion.SetResult(result);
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
