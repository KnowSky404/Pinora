using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationSelectionTests
{
    private static BitmapSource Sheet() => new Whiteboard(320, 200, false).Create();

    [Fact]
    public async Task SameFrozenMarkCanBeHitOnTwoDifferentDispatchers()
    {
        AnnotationLayer? layer = null;
        AnnotationLayer.Mark? mark = null;
        await StaThread.Run(() =>
        {
            layer = new AnnotationLayer(Sheet());
            mark = layer.Create(MarkTool.Redact, [new(8, 8), new(32, 32)], Brushes.Black, 2, "");
            layer.Add(mark.Tool, mark);
            Assert.Same(mark, layer.Hit(new(12, 12)));
        });
        await StaThread.Run(() =>
        {
            Assert.Same(mark, layer!.Hit(new(12, 12)));
            Assert.Same(mark, layer.Hit(new(14, 14)));
        });
    }

    [Fact]
    public Task ReplacementKeepsOrderNumberAndHistory() => StaThread.Run(() =>
    {
        var layer = new AnnotationLayer(Sheet()) { Series = "A" };
        var first = layer.Create(MarkTool.Number, [new(40, 40)], Brushes.Red, 3, "");
        layer.Add(first.Tool, first);
        var top = layer.Create(MarkTool.Number, [new(90, 40)], Brushes.Blue, 3, "");
        layer.Add(top.Tool, top);
        layer.Series = "B";
        var moved = layer.Move(first, new Vector(50, 0));
        layer.ReplaceMark(first, moved);
        Assert.Same(top, layer.Hit(new(90, 40)));
        Assert.Null(layer.Hit(new(40, 40)));
        Assert.Equal(1, moved.Number);
        Assert.Equal("A", moved.Series);
        layer.Undo();
        Assert.Same(first, layer.Hit(new(40, 40)));
        layer.Redo();
        layer.ReplaceMark(top, null);
        Assert.Same(moved, layer.Hit(new(90, 40)));
        layer.Undo();
        Assert.Same(top, layer.Hit(new(90, 40)));
        layer.ReplaceMark(top, layer.Restyle(top, top.Appearance! with { Color = Brushes.Green, Angle = 90 }));
        Assert.False(layer.CanRedo);
        Assert.Equal(2, layer.Hit(new(90, 40))!.Number);
    });

    [Fact]
    public Task RotatedResizeKeepsOppositeHandleFixedAndSupportsUndo() => StaThread.Run(() =>
    {
        foreach (var tool in new[] { MarkTool.Arrow, MarkTool.Line, MarkTool.Rectangle, MarkTool.Ellipse })
        foreach (int angle in new[] { 30, 90, 315 })
        foreach (int endpoint in new[] { 0, 1 })
        {
            var layer = new AnnotationLayer(Sheet());
            var mark = layer.Create(tool, [new(90, 60), new(160, 120)], Brushes.Red, 4, "", angle: angle);
            layer.Add(tool, mark);
            Assert.True(mark.HasHandles);
            var target = mark.Handle(endpoint) + new Vector(25, 8);
            var resized = layer.Resize(mark, endpoint, target);
            Assert.InRange((resized.Handle(endpoint) - target).Length, 0, .01);
            Assert.InRange((resized.Handle(1 - endpoint) - mark.Handle(1 - endpoint)).Length, 0, .01);
            layer.ReplaceMark(mark, resized);
            layer.Undo();
            Assert.True(layer.CanRedo);
            layer.Redo();
            Assert.Equal(angle, resized.Appearance!.Angle);
        }
    });

    [Fact]
    public Task DuplicateNumberUsesOriginalSeriesAndDoesNotExposeRedactedMarks() => StaThread.Run(() =>
    {
        var layer = new AnnotationLayer(Sheet()) { Series = "A" };
        var number = layer.Create(MarkTool.Number, [new(50, 50)], Brushes.Blue, 3, "");
        layer.Add(number.Tool, number);
        layer.Series = "B";
        var copy = layer.Duplicate(number);
        Assert.Equal("A", copy.Series);
        Assert.Equal(2, copy.Number);
        Assert.Equal(1, layer.NextNumber);
        Assert.Same(copy, layer.Hit(new(62, 62)));
        layer.Undo();
        Assert.Same(number, layer.Hit(new(50, 50)));
        layer.Redo();
        Assert.Same(copy, layer.Hit(new(62, 62)));
        var cover = layer.Create(MarkTool.Redact, [new(40, 40), new(70, 70)], Brushes.Black, 2, "");
        layer.Add(cover.Tool, cover);
        Assert.Throws<InvalidOperationException>(() => layer.Duplicate(number));
    });

    [Fact]
    public Task EndpointsAndMovementAreBoundedAndReversible() => StaThread.Run(() =>
    {
        var layer = new AnnotationLayer(Sheet());
        var shape = layer.Create(MarkTool.Rectangle, [new(10, 10), new(100, 80)], Brushes.Blue, 2, "");
        layer.Add(shape.Tool, shape);
        Assert.Null(layer.Hit(new(50, 45)));
        Assert.Same(shape, layer.Hit(new(12, 50), 3));
        var resized = layer.Resize(shape, 1, new(350, 150));
        Assert.Equal(new Point(320, 150), resized.Points[1]);
        Assert.Same(resized, layer.Resize(resized, 0, new(320, 20)));
        layer.ReplaceMark(shape, resized);
        Assert.Same(resized, layer.Hit(new(170, 150)));
        layer.Undo();
        Assert.Same(shape, layer.Hit(new(50, 80)));
        var moved = layer.Move(shape, new(-500, -500));
        Assert.Equal(0, moved.Bounds.Left, 4);
        Assert.Equal(0, moved.Bounds.Top, 4);
    });

    [Fact]
    public async Task CannotMoveIntoOrOutOfLaterPixelEffects()
    {
        var layer = new AnnotationLayer(Sheet());
        var mark = layer.Create(MarkTool.Redact, [new(10, 10), new(50, 50)], Brushes.Black, 3, "");
        layer.Add(mark.Tool, mark);
        await layer.ApplyEffect(MarkTool.Blur, new Rect(80, 10, 40, 40), 3, false, default);
        Assert.Throws<InvalidOperationException>(() => layer.ReplaceMark(mark, layer.Move(mark, new(70, 0))));
        await layer.ApplyEffect(MarkTool.Mosaic, new Rect(40, 40, 20, 20), 4, false, default);
        Assert.Throws<InvalidOperationException>(() => layer.ReplaceMark(mark, layer.Move(mark, new(120, 0))));
        Assert.Throws<InvalidOperationException>(() => layer.ReplaceMark(mark, null));
        layer.Undo();
        layer.Undo();
        layer.ReplaceMark(mark, layer.Move(mark, new(70, 0)));
        var result = await layer.FlattenAsync(default);
        var pixel = new byte[4];
        result.CopyPixels(new Int32Rect(90, 20, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
        result.CopyPixels(new Int32Rect(20, 20, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixel);
    }

    private static KeyEventArgs Press(UIElement source, Key key)
    {
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        source.RaiseEvent(input);
        return input;
    }

    [Fact]
    public Task SliderEnterLeavesPolylineVerticesInProgress() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(Sheet(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            editor.ToolButton(MarkTool.Polyline).IsChecked = true;
            editor.Vertex(new(10, 40), false);
            editor.Vertex(new(90, 40), false);
            editor.UpdateLayout();
            Assert.True(editor.Stroke.Focus());
            Press(editor.Stroke, Key.Enter);
            Assert.False(editor.Layer.CanUndo);
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Assert.True(view.Focus());
            Assert.True(Press(view, Key.Enter).Handled);
            Assert.NotNull(editor.Layer.Hit(new(50, 40)));
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(Key.Back, false)]
    [InlineData(Key.Enter, false)]
    [InlineData(Key.Enter, true)]
    public Task ExportFieldsLeaveAllPolylineVerticesForCanvasEnter(Key key, bool colors) => StaThread.Run(() =>
    {
        int outputs = 0;
        var editor = new EditorWindow(Sheet(), (_, _, _) => { outputs++; return Task.FromResult(false); });
        try
        {
            editor.Show();
            editor.ToolButton(MarkTool.Polyline).IsChecked = true;
            Point[] vertices = [new(10, 40), new(90, 40), new(90, 120)];
            foreach (var point in vertices) editor.Vertex(point, false);
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.UpdateLayout();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Control[] fields = colors ? [editor.EdgeColor, editor.ShadowColor, editor.Matte]
                : [editor.Radius, editor.Edge, editor.Shadow, editor.Strength];
            foreach (var field in fields)
            {
                if (field is HexColorField color) color.FocusInput();
                else Assert.True(field.Focus());
                Assert.True(field.IsKeyboardFocusWithin);
                var input = Assert.IsType<TextBox>(Keyboard.FocusedElement);
                Press(input, key);
                Assert.Equal(vertices, view.Preview?.Points);
                Assert.False(editor.Layer.CanUndo);
            }

            Assert.True(view.Focus());
            Assert.True(Press(view, Key.Enter).Handled);
            Assert.Null(view.Preview);
            Assert.Equal(vertices, editor.Layer.Hit(new(90, 80))?.Points);
            Assert.Equal(0, outputs);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task EnterOnWidthSliderKeepsTheSelectedLineAsADraft() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(Sheet(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            var line = editor.Layer.Create(MarkTool.Line, [new(10, 40), new(90, 40)], Brushes.Red, 3, "");
            editor.Layer.Add(line.Tool, line);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            Point point = new(50, 40);
            editor.SelectAt(point);
            editor.UpdateLayout();
            var width = editor.EditWidth;
            Assert.True(width.Focus());
            var right = Press(width, Key.Right);
            Assert.False(right.Handled);
            right.RoutedEvent = Keyboard.KeyDownEvent;
            width.RaiseEvent(right);
            Assert.Equal(4, width.Value);

            Press(width, Key.Enter);
            Press(editor, Key.Enter);
            Assert.Same(width, Keyboard.FocusedElement);
            Assert.True(view.Focus());
            Press(width, Key.Enter);
            Assert.Same(line, view.Selected);
            Assert.Same(line, editor.Layer.Hit(point));
            Assert.Equal(4, view.Draft!.Appearance!.Width);

            Assert.True(Press(view, Key.Enter).Handled);
            Assert.Null(view.Selected);
            Assert.Equal(4, editor.Layer.Hit(point)!.Appearance!.Width);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task EscapeFromPickerCancelsOnlyTheColorDraft() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(Sheet(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var layer = editor.Layer;
            var mark = layer.Create(MarkTool.Text, [new(20, 40)], Brushes.Crimson, 3, "第一版");
            layer.Add(mark.Tool, mark);
            Point point = new(mark.Bounds.Left + 2, mark.Bounds.Top + 2);
            editor.Commands.Children.Insert(0, new Border { Visibility = Visibility.Collapsed });
            editor.FocusDrawing();
            Assert.True(Press(editor, Key.V).Handled);
            Assert.True(editor.ToolButton(MarkTool.Select).IsChecked);
            editor.SelectAt(point);
            Assert.Equal("第一版", editor.EditText.Text);
            Assert.True(editor.EditColor.IsVisible);
            editor.EditText.Text = "Draft";
            editor.UpdateLayout();
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            var field = editor.EditColor;
            var row = Assert.IsType<StackPanel>(field.Content);
            var popup = Assert.IsType<Popup>(row.Children[2]);
            var swatch = Assert.IsType<Button>(row.Children[1]);
            Slider OpenAndChangeColor()
            {
                swatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(popup.IsOpen, $"Picker on loaded swatch {swatch.IsLoaded}, field loaded {field.IsLoaded}, popup loaded {popup.IsLoaded}.");
                var options = Assert.IsType<StackPanel>(Assert.IsType<Border>(popup.Child).Child);
                var red = options.Children.OfType<Slider>().First();
                red.Value = 42;
                Assert.Equal("#2A143C", field.Text);
                return red;
            }

            OpenAndChangeColor();
            // The swatch's preview route tunnels through the editor even while the popup owns focus.
            Assert.False(Press(swatch, Key.E).Handled);
            Assert.True(editor.HeaderScroll.IsVisible && popup.IsOpen);
            Assert.False(Press(swatch, Key.Delete).Handled);
            Assert.True(Press(swatch, Key.Escape).Handled);
            Assert.False(popup.IsOpen);
            Assert.Equal("#DC143C", field.Text);

            var popupSlider = OpenAndChangeColor();
            Assert.False(Press(popupSlider, Key.Delete).Handled);
            Assert.True(Press(popupSlider, Key.Escape).Handled);
            Assert.False(popup.IsOpen);
            Assert.Equal("#DC143C", field.Text);
            Assert.True(editor.IsVisible);
            Assert.True(editor.EditColor.IsVisible);
            Assert.Equal("Draft", editor.EditText.Text);
            Assert.Same(mark, layer.Hit(point));

            OpenAndChangeColor();
            var panel = Assert.IsType<StackPanel>(Assert.IsType<Border>(popup.Child).Child);
            var hex = Assert.Single(panel.Children.OfType<TextBox>());
            var apply = Assert.IsType<Button>(Assert.IsType<StackPanel>(panel.Children[^1]).Children[1]);
            hex.Text = "#GGGGGG";
            Assert.False(apply.IsEnabled);
            Assert.False(editor.ApplyEdit.IsEnabled);
            popup.IsOpen = false;
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(editor.ApplyEdit.IsEnabled);
            Assert.Equal("#DC143C", field.Text);
            OpenAndChangeColor();
            hex.Text = "#13579B";
            Assert.True(Press(hex, Key.Enter).Handled);
            Assert.False(popup.IsOpen);
            Assert.Equal("#13579B", field.Text);
            swatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            hex.Text = "#2468AC";
            Assert.Equal(new double[] { 36, 104, 172 }, panel.Children.OfType<Slider>().Select(s => s.Value));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(popup.IsOpen);
            Assert.Equal("#2468AC", field.Text);
            swatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            hex.Text = "#13579B";
            panel.Children.OfType<Slider>().First().Value = 42;
            Assert.Equal("#2A579B", field.Text);
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("#2A579B", field.Text);

            Assert.True(Press(editor, Key.Escape).Handled);
            Assert.False(editor.EditColor.IsVisible);
            Assert.True(editor.IsVisible);
            editor.SelectAt(point);
            Assert.True(Press(editor, Key.Delete).Handled);
            Assert.Null(layer.Hit(point));
        }
        finally { if (editor.IsVisible) editor.Close(); }
    });

    [Fact]
    public Task EditorChangesChineseTextAsOneEditAndCancelsInvalidInput() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(Sheet(), (_, _, _) => Task.FromResult(false));
        void Press(Key key) => editor.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(editor)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            editor.Show();
            var layer = editor.Layer;
            var mark = layer.Create(MarkTool.Text, [new(20, 40)], Brushes.Crimson, 3, "第一版");
            layer.Add(mark.Tool, mark);
            var point = new Point(mark.Bounds.Left + 2, mark.Bounds.Top + 2);
            Press(Key.V);
            editor.SelectAt(point);
            Assert.Equal("第一版", editor.EditText.Text);
            editor.EditText.Text = "修改后的标注";
            editor.EditWidth.Value = 5;
            editor.EditColor.Text = "#XYZXYZ";
            Assert.False(editor.ApplyEdit.IsEnabled);
            editor.EditColor.Text = "#2468AC";
            Click(editor.ApplyEdit);
            var edited = layer.Hit(new(35, 58))!;
            Assert.Equal("修改后的标注", edited.Appearance!.Text);
            Assert.Equal(Color.FromRgb(0x24, 0x68, 0xAC), Assert.IsType<SolidColorBrush>(edited.Appearance.Color).Color);
            Assert.Equal(5, edited.Appearance.Width);
            Click(editor.Undo);
            Assert.Same(mark, layer.Hit(point));
            Click(editor.Redo);
            editor.SelectAt(new(35, 58));
            editor.EditText.Text = " ";
            Assert.False(editor.ApplyEdit.IsEnabled);
            Press(Key.Escape);
            Assert.Same(edited, layer.Hit(new(35, 58)));
            editor.SelectAt(new(35, 58));
            Press(Key.Delete);
            Assert.Null(layer.Hit(new(35, 58)));
            Click(editor.Undo);
            Assert.Same(edited, layer.Hit(new(35, 58)));
        }
        finally { editor.Close(); }
    });
}
