using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class KeyboardLabelSelectionTests
{
    private static void Press(UIElement target, Key key)
    {
        Assert.Same(target, Keyboard.FocusedElement);
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    [Fact]
    public Task CycleSkipsRedactedTextAndOnlyMovementCreatesHistory() => StaThread.Run(() =>
    {
        var image = new Whiteboard(480, 240, false).Create();
        var layer = new AnnotationLayer(image);
        var older = layer.Create(MarkTool.Number, [new(80, 90)], Brushes.Red, 3, "older");
        layer.Add(older.Tool, older);
        var newest = layer.Create(MarkTool.Number, [new(80, 90)], Brushes.Blue, 3, "newest");
        layer.Add(newest.Tool, newest);
        layer.Add(MarkTool.Text, layer.Create(MarkTool.Text, [new(320, 40)], Brushes.Red, 3, "private"));
        layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact, [new(310, 30), new(460, 100)], Brushes.Black, 3, ""));
        int outputs = 0;
        var editor = new EditorWindow(image, (_, _, _) => { outputs++; return Task.FromResult(false); },
            existing: layer.DraftCopy());
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.EditText.TextChanged += (_, _) => Assert.NotEqual("private", editor.EditText.Text);
            editor.FocusDrawing();
            Press(view, Key.V);
            Press(view, Key.Space);
            Assert.Same(newest, view.Selected);
            Assert.Equal("newest", editor.EditText.Text);
            editor.UpdateLayout();
            Assert.True(editor.EditText.Focus());
            Press(editor.EditText, Key.Space);
            Assert.Same(newest, view.Selected);
            editor.FocusDrawing();
            Press(view, Key.Space);
            Assert.Same(older, view.Selected);
            Assert.Equal("older", editor.EditText.Text);
            Assert.False(editor.Layer.CanUndo);

            Press(view, Key.Right);
            Assert.Equal(new Point(81, 90), Assert.Single(view.Selected!.Points));
            Press(view, Key.Space);
            Assert.Same(newest, view.Selected);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(editor.Layer.CanUndo);
            Press(view, Key.Space);
            Press(view, Key.Space);
            Assert.Same(older, view.Selected);

            editor.EditColor.Text = "#XYZXYZ";
            Assert.False(editor.ApplyEdit.IsEnabled);
            Press(view, Key.Space);
            Assert.Same(older, view.Selected);
            Assert.Equal("#XYZXYZ", editor.EditColor.Text);
            Assert.Equal(0, outputs);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task SelectShortcutKeepsFocusAndCandidatesOnTheSecondOverlay() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var left = new PixelRect(work.X, work.Y, 380, 300);
        var area = left with { Width = 760 };
        var frame = new Whiteboard(380, 300, false).Create();
        var owner = new OverlayWindow(left, frame);
        var other = new OverlayWindow(left with { X = left.Right }, frame);
        var editor = new EditorWindow(new Whiteboard(760, 300, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            var layer = editor.Layer;
            var right = layer.Create(MarkTool.Text, [new(480, 80)], Brushes.Blue, 3, "right");
            layer.Add(right.Tool, right);
            layer.Add(MarkTool.Text, layer.Create(MarkTool.Text, [new(100, 80)], Brushes.Red, 3, "left"));
            owner.ShowOnDisplay();
            other.ShowOnDisplay();
            owner.ShowActions(area);
            owner.BeginAnnotation(editor, area, true);
            other.BeginAnnotation(editor, area, false);
            other.Activate();
            other.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var view = Assert.Single(((Grid)other.Content).Children.OfType<Canvas>()
                .SelectMany(c => c.Children.OfType<AnnotationSurface>()));
            Assert.True(view.Focus());
            Press(view, Key.V);
            Assert.True(editor.ToolButton(MarkTool.Select).IsChecked);
            Press(view, Key.Space);
            Assert.Same(right, view.Selected);
            Assert.Equal("right", editor.EditText.Text);
            Assert.Same(view, Keyboard.FocusedElement);
        }
        finally
        {
            editor.Close();
            owner.EndAnnotation();
            other.EndAnnotation();
            owner.Close();
            other.Close();
        }
    });
}
