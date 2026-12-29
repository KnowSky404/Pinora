using System.Windows;
using System.Windows.Media;
using Pinora.App.Presentation;
using Xunit;
using Mark = Pinora.App.Presentation.AnnotationLayer.Mark;

namespace Pinora.Windows.Tests;

public sealed class LabelOrderTests
{
    private static readonly Rect Canvas = new(0, 0, 320, 200);
    private static AnnotationLayer Layer() => new(new Whiteboard(320, 200, false).Create());

    private static Mark Add(AnnotationLayer layer, MarkTool tool, List<Point> points)
    {
        var mark = layer.Create(tool, points, Brushes.Red, 3, "label");
        layer.Add(tool, mark);
        return mark;
    }

    [Fact]
    public Task OverlappingLabelsCycleByStackingOrderAcrossMovesAndUndo() => StaThread.Run(() =>
    {
        var layer = Layer();
        Assert.Null(layer.NextLabel(null, Canvas));
        var bottom = Add(layer, MarkTool.Text, [new(60, 60)]);
        var line = Add(layer, MarkTool.Line, [new(40, 70), new(120, 70)]);
        var middle = Add(layer, MarkTool.Number, [new(60, 60)]);
        var top = Add(layer, MarkTool.Text, [new(60, 60)]);
        Assert.Same(top, layer.NextLabel(null, Canvas));
        Assert.Same(top, layer.NextLabel(line, Canvas));
        Assert.Same(middle, layer.NextLabel(top, Canvas));
        Assert.Same(bottom, layer.NextLabel(middle, Canvas));
        Assert.Same(top, layer.NextLabel(bottom, Canvas));

        var moved = layer.Move(middle, new Vector(10, 0));
        layer.ReplaceMark(middle, moved);
        Assert.Same(moved, layer.NextLabel(top, Canvas));
        Assert.Same(bottom, layer.NextLabel(moved, Canvas));
        layer.Undo();
        Assert.Same(middle, layer.NextLabel(top, Canvas));
        layer.Redo();
        Assert.Same(moved, layer.NextLabel(top, Canvas));
    });

    [Fact]
    public Task AClippedOrRedactedCaptionExcludesTheEntireNumber() => StaThread.Run(() =>
    {
        var layer = Layer();
        var step = Add(layer, MarkTool.Number, [new(60, 60)]);
        Assert.Same(step, layer.NextLabel(null, step.Bounds));
        double edge = step.Bounds.Right - 1;
        Assert.Null(layer.NextLabel(null, new Rect(0, 0, edge, 200)));
        Add(layer, MarkTool.Redact, [new(edge, 20), new(edge + 8, 100)]);
        Assert.Null(layer.NextLabel(null, Canvas));
        Assert.Throws<InvalidOperationException>(() => layer.Duplicate(step));

        var visible = Add(layer, MarkTool.Text, [new(edge - 4, 50)]);
        Assert.Same(visible, layer.NextLabel(visible, Canvas));
        layer.Undo();
        Assert.Null(layer.NextLabel(null, Canvas));
        layer.Undo();
        Assert.Same(step, layer.NextLabel(null, Canvas));
    });

    [Fact]
    public async Task LaterPixelEffectsBlockSelectionAndDuplicationUntilUndone()
    {
        foreach (var tool in new[] { MarkTool.Mosaic, MarkTool.Blur, MarkTool.Magnify })
        {
            var layer = Layer();
            var text = Add(layer, MarkTool.Text, [new(40, 40)]);
            await layer.ApplyEffect(tool, new Rect(36, 36, 32, 32), 4, true, default);
            Assert.Null(layer.NextLabel(null, Canvas));
            Assert.Throws<InvalidOperationException>(() => layer.Duplicate(text));
            layer.Undo();
            Assert.Same(text, layer.NextLabel(null, Canvas));
            layer.Redo();
            Assert.Null(layer.NextLabel(null, Canvas));
        }
    }
}
