using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationWorkflowTests
{
    [Fact]
    public Task UndoingLastDraftVertexRestoresRedoOfPreviousMark() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(200, 100, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.ToolButton(MarkTool.Polyline).IsChecked = true;
            editor.Vertex(new(10, 10), false);
            editor.Vertex(new(80, 10), false);
            editor.Vertex(new(80, 10), true);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.Redo.IsEnabled);

            editor.Vertex(new(30, 50), false);
            Assert.True(editor.Undo.IsEnabled);
            Assert.False(editor.Redo.IsEnabled);
            Assert.True(editor.Layer.CanRedo);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.Redo.IsEnabled);
            editor.Redo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(editor.Layer.Hit(new(40, 10), 2));
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task PathAndStepAreSingleObjectsAndReorderedColorsRetainIdentity() => StaThread.Run(() =>
    {
        var prefs = new CapturePreferences { PaletteOrder = "210345", RememberStyles = true };
        var editor = new EditorWindow(new Whiteboard(400, 160, false).Create(), (_,_,_) => Task.FromResult(false), prefs);
        try
        {
            editor.ToolButton(MarkTool.Polyline).IsChecked = true;
            Assert.Equal(2, editor.ColorsList.SelectedIndex);
            editor.Vertex(new(20,20), false);
            editor.Vertex(new(60,80), false);
            editor.Vertex(new(110,20), false);
            editor.Vertex(new(110,20), true);
            var path = editor.Layer.Hit(new(40,50), 2)!;
            Assert.Equal(3, path.Points.Length);
            var rotated = editor.Layer.Restyle(path, path.Appearance! with { Angle = 45 });
            var moved = editor.Layer.Resize(rotated, 1, new Point(100,100));
            Assert.True((moved.Handle(1) - new Point(100,100)).Length < .001);
            Assert.True((rotated.Handle(0) - moved.Handle(0)).Length < .001);
            Assert.True((rotated.Handle(2) - moved.Handle(2)).Length < .001);
            Assert.Equal(Brushes.Crimson, path.Appearance!.Color);
            editor.Layer.Undo();
            Assert.False(editor.Layer.CanUndo);
            var step = editor.Layer.Create(MarkTool.Number, [new(340,80)], Brushes.Crimson, 3, "保存图片");
            editor.Layer.Add(step.Tool, step);
            Assert.True(step.Bounds.Left < 280 && step.Bounds.Right <= 400);
            var copy = editor.Layer.Duplicate(step);
            Assert.Equal("保存图片", copy.Appearance!.Text);
            Assert.Equal(2, copy.Number);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task StartupToolAndPaletteCanBeRestoredWithoutRecoloringSavedStyles() => StaThread.Run(() =>
    {
        var prefs = new CapturePreferences { StartTool = "Number", ShowToolOptions = true, PaletteOrder = "432105",
            RememberStyles = true, ToolStyles = new() { ["Number"] = new(3, 5) } };
        var editor = new EditorWindow(new Whiteboard(320,160,false).Create(), (_,_,_) => Task.FromResult(false), prefs);
        try
        {
            Assert.True(editor.ToolButton(MarkTool.Number).IsChecked);
            Assert.Equal(Visibility.Visible, editor.Options.Visibility);
            Assert.Equal(1, editor.ColorsList.SelectedIndex);
            Assert.Equal(3, editor.StyleSnapshot()["Number"].Color);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public async Task LensRebuildsPixelsAtDestinationAndUndoesAsOneChange()
    {
        var bytes = new byte[128*64*4];
        new Random(93).NextBytes(bytes);
        var image = BitmapSource.Create(128,64,96,96,PixelFormats.Bgr32,null,bytes,512);
        image.Freeze();
        var layer = new AnnotationLayer(image);
        await layer.ApplyEffect(MarkTool.Magnify, new(6,6,40,40), 3, true, default);
        var original = layer.Hit(new(26,26))!;
        await layer.MoveLens(original, new(60,0), 3, true, default);
        var expected = new AnnotationLayer(image);
        await expected.ApplyEffect(MarkTool.Magnify, new(66,6,40,40), 3, true, default);
        var result = new byte[bytes.Length];
        (await layer.FlattenAsync(default)).CopyPixels(result,512,0);
        (await expected.FlattenAsync(default)).CopyPixels(bytes,512,0);
        Assert.Equal(bytes, result);
        layer.Undo();
        Assert.Same(original, layer.Hit(new(26,26)));
        layer.Redo();
        Assert.Null(layer.Hit(new(26,26)));
    }
}
