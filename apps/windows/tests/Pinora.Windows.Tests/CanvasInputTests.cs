using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class CanvasInputTests
{
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static KeyEventArgs Press(UIElement source, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        source.RaiseEvent(e);
        return e;
    }

    private static TextBox Start(EditorWindow editor, AnnotationSurface surface, Point point)
    {
        editor.BeginAt(surface, point, default, 1);
        surface.UpdateLayout();
        var input = Assert.Single(surface.Children.OfType<TextBox>());
        Assert.Equal("AnnotationCanvasInput", AutomationProperties.GetAutomationId(input));
        Assert.Same(input, Keyboard.FocusedElement);
        return input;
    }

    private static void Compose(EditorWindow editor, TextBox field)
    {
        var composition = new TextComposition(InputManager.Current, field, "拼", TextCompositionAutoComplete.Off);
        void Raise(RoutedEvent phase) => field.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            { RoutedEvent = phase });
        Raise(TextCompositionManager.PreviewTextInputStartEvent);
        Raise(TextCompositionManager.PreviewTextInputUpdateEvent);
        Assert.Contains(Ui.Chinese ? "输入法" : "input method", editor.CompletionHint.Text);
        foreach (var key in new[] { Key.ImeProcessed, Key.Space, Key.Enter, Key.Escape })
            Assert.False(Press(field, key).Handled);
        Assert.Same(field, Keyboard.FocusedElement);
        Raise(TextCompositionManager.PreviewTextInputEvent);
        Assert.DoesNotContain(Ui.Chinese ? "输入法" : "input method", editor.CompletionHint.Text);
    }

    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task CompositionAndEditingKeepEnterAndEscapeLocal(string language, bool step) => StaThread.Run(() =>
    {
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
        int outputs = 0;
        var editor = new EditorWindow(new Whiteboard(320, 180, false).Create(),
            (_, _, _) => { outputs++; return Task.FromResult(false); });
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.ToolButton(step ? MarkTool.Number : MarkTool.Text).IsChecked = true;
            Point anchor = new(60, 50);
            var field = Start(editor, view, anchor);
            Assert.True(editor.CompletionHint.IsVisible);
            Compose(editor, field);
            Assert.False(editor.Layer.CanUndo);
            field.Text = "第一版";
            Assert.True(Press(field, Key.Enter).Handled);
            var point = step ? anchor : new Point(72, 65);
            var original = editor.Layer.Hit(point)!;
            Assert.Equal("第一版", original.Appearance!.Text);

            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(point);
            editor.UpdateLayout();
            Assert.True(editor.EditText.Focus());
            Compose(editor, editor.EditText);
            Assert.Contains(Ui.Chinese ? "应用当前标注" : "applies this annotation", editor.CompletionHint.Text);
            editor.EditText.Text = "第二版";
            Assert.True(Press(editor.EditText, Key.Enter).Handled);
            Assert.Equal("第二版", editor.Layer.Hit(point)!.Appearance!.Text);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(original, editor.Layer.Hit(point));
            editor.SelectAt(point);
            editor.UpdateLayout();
            Assert.True(editor.EditText.Focus());
            editor.EditText.Text = "取消";
            Assert.True(Press(editor.EditText, Key.Escape).Handled);
            Assert.Null(view.Selected);
            Assert.Same(original, editor.Layer.Hit(point));
            Assert.True(editor.IsVisible);
            Assert.Equal(0, outputs);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(editor.Layer.CanUndo);
        }
        finally { editor.Close(); }
    });

    private static TextBox StartWithSpace(AnnotationSurface view)
    {
        Assert.Same(view, Keyboard.FocusedElement);
        Assert.True(Press(view, Key.Space).Handled);
        var field = Assert.Single(view.Children.OfType<TextBox>());
        Assert.Same(field, Keyboard.FocusedElement);
        Assert.False(Press(field, Key.Space).Handled);
        Assert.Same(field, Assert.Single(view.Children.OfType<TextBox>()));
        return field;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SpacePlacesAndCyclesLabelsAtTheScrolledViewportCenter(bool step) => StaThread.Run(() =>
    {
        int outputs = 0;
        var editor = new EditorWindow(new Whiteboard(1200, 800, false).Create(),
            (_, _, _) => { outputs++; return Task.FromResult(false); });
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.ToolButton(step ? MarkTool.Number : MarkTool.Text).IsChecked = true;
            editor.Zoom.SelectedIndex = 3;
            editor.UpdateLayout();
            Assert.True(editor.Zoom.Focus());
            Press(editor.Zoom, Key.Space);
            Assert.Empty(view.Children);
            Assert.False(editor.Layer.CanUndo);

            editor.FocusDrawing();
            editor.UpdateZoom(new DpiScale(1, 1));
            editor.UpdateLayout();
            var viewport = editor.Viewport;
            viewport.ScrollToHorizontalOffset(172);
            viewport.ScrollToVerticalOffset(94);
            Pump();
            Assert.True(viewport.HorizontalOffset > 0 && viewport.VerticalOffset > 0);
            Point center = new((viewport.HorizontalOffset + viewport.ViewportWidth / 2) / 2,
                (viewport.VerticalOffset + viewport.ViewportHeight / 2) / 2);

            var field = StartWithSpace(view);
            field.Text = "discard";
            Assert.True(Press(field, Key.Escape).Handled);
            Assert.False(editor.Layer.CanUndo);
            Assert.Equal(1, editor.Layer.NextNumber);

            field = StartWithSpace(view);
            if (!step) field.Text = "label";
            Assert.True(Press(field, Key.Enter).Handled);
            Assert.Empty(view.Children);
            var hit = step ? center : center + new Vector(10, 12);
            var mark = Assert.IsType<AnnotationLayer.Mark>(editor.Layer.Hit(hit));
            Assert.InRange((Assert.Single(mark.Points) - center).Length, 0, 1);
            if (step) Assert.Equal(1, mark.Number);
            else Assert.Equal("label", mark.Appearance!.Text);

            var next = StartWithSpace(view);
            next.Text = "second";
            Assert.True(Press(next, Key.Enter).Handled);
            Assert.True(Press(view, Key.V).Handled);
            Assert.True(Press(view, Key.Space).Handled);
            Assert.Equal("second", editor.EditText.Text);
            Assert.True(Press(view, Key.Space).Handled);
            Assert.Same(mark, view.Selected);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(mark, editor.Layer.Hit(hit));
            Assert.True(editor.IsVisible && editor.IsEnabled);
            Assert.Equal(0, outputs);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(editor.Layer.CanUndo);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task TextIsAnchoredInImagePixelsAndEditingKeepsItsOwnShortcuts() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(320, 150, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var surface = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.ToolButton(MarkTool.Text).IsChecked = true;
            editor.Zoom.SelectedIndex = 1;
            editor.UpdateZoom(new DpiScale(1.5, 1.5));
            editor.UpdateLayout();
            Point point = new(60, 45);
            var field = Start(editor, surface, point);
            Assert.Equal(point.X, Canvas.GetLeft(field));
            Assert.Equal(point.Y, Canvas.GetTop(field));
            foreach (var key in new[] { Key.ImeProcessed, Key.V, Key.E, Key.Back, Key.Delete })
                Assert.False(Press(field, key).Handled);
            Assert.True(editor.ToolButton(MarkTool.Text).IsChecked);
            field.Text = "第一版";
            Assert.False(editor.Layer.CanUndo);
            Assert.True(Press(field, Key.Enter).Handled);
            Assert.Empty(surface.Children);
            Assert.Same(surface, Keyboard.FocusedElement);
            var mark = editor.Layer.Hit(new(72, 60))!;
            Assert.Equal(point, Assert.Single(mark.Points));
            Assert.Equal("第一版", mark.Appearance!.Text);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(editor.Layer.CanUndo);
            field = Start(editor, surface, point);
            field.Text = "放弃";
            Assert.True(Press(field, Key.Escape).Handled);
            Assert.True(editor.IsVisible);
            Assert.True(editor.Layer.CanRedo);
            field = Start(editor, surface, point);
            field.Text = "  ";
            Press(field, Key.Enter);
            Assert.False(editor.Layer.CanUndo);
            Assert.True(editor.Layer.CanRedo);
            editor.Redo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.BeginAt(surface, new(72, 60), default, 2);
            Assert.True(editor.ToolButton(MarkTool.Select).IsChecked);
            Assert.Equal("第一版", editor.EditText.Text);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task MouseDownStartsDraftUntilLayerLimitAndUndoMakesRoom() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(320, 150, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            var layer = editor.Layer;
            var mark = layer.Create(MarkTool.Line, [new(2, 2), new(12, 12)], Brushes.Black, 1, "");
            for (int i = 0; i < 512; ++i) layer.Add(mark.Tool, mark);
            void Click() => view.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Click();
            Assert.False(layer.CanAdd);
            Assert.Empty(view.Children);
            Assert.Null(view.Preview);
            layer.Undo();
            Click();
            Assert.True(layer.CanAdd);
            Assert.False(view.IsMouseCaptured);
            Assert.Equal(1, view.Preview!.Number);
            var field = Assert.Single(view.Children.OfType<TextBox>());
            Assert.True(Press(field, Key.Enter).Handled);
            Assert.False(layer.CanAdd);
            Assert.Equal(2, layer.NextNumber);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task StepsAllowEmptyCaptionsAndCommitOnceOnNextClickToolChangeOrBlur() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(480, 240, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            editor.Series.SelectedIndex = 1;
            var first = Start(editor, view, new(40, 40));
            Assert.False(first.IsHitTestVisible);
            Assert.Equal(1, view.Preview!.Number);
            Assert.Equal("A", view.Preview.Series);
            Assert.False(editor.Layer.CanUndo);
            var second = Start(editor, view, new(110, 40));
            Assert.Equal(1, editor.Layer.Hit(new(40, 40))!.Number);
            Assert.Equal(2, view.Preview!.Number);
            Assert.True(Press(second, Key.Escape).Handled);
            Assert.Null(view.Preview);
            Assert.Equal(2, editor.Layer.NextNumber);
            second = Start(editor, view, new(110, 40));
            second.Text = "说明";
            editor.ToolButton(MarkTool.Text).IsChecked = true;
            Assert.Empty(view.Children);
            Assert.Equal("说明", editor.Layer.Hit(new(110, 40))!.Appearance!.Text);
            var field = Start(editor, view, new(479, 239));
            field.Text = "边界";
            editor.UpdateLayout();
            Assert.InRange(Canvas.GetLeft(field) + field.ActualWidth, 1, 480.01);
            Assert.InRange(Canvas.GetTop(field) + field.ActualHeight, 1, 240.01);
            editor.FocusDrawing();
            Assert.Empty(view.Children);
            var text = editor.Layer.Hit(new(470, 230))!;
            Assert.Equal("边界", text.Appearance!.Text);
            Assert.True(text.Bounds.Right <= 480.01 && text.Bounds.Bottom <= 240.01);
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(editor.Layer.Hit(new(470, 230)));
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(editor.Layer.Hit(new(110, 40)));
            Assert.NotNull(editor.Layer.Hit(new(40, 40)));
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task TwoOverlaysSharePreviewButOnlyClickedScreenHostsTheField() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var left = new PixelRect(work.X, work.Y, 380, 300);
        var right = left with { X = left.Right };
        var frame = new Whiteboard(380, 300, false).Create();
        var owner = new OverlayWindow(left, frame);
        var other = new OverlayWindow(right, frame);
        int outputs = 0;
        var editor = new EditorWindow(new Whiteboard(760, 300, false).Create(), (_, _, _) =>
        {
            outputs++;
            return Task.FromResult(false);
        });
        static AnnotationSurface View(OverlayWindow window) =>
            Assert.Single(((Grid)window.Content).Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<AnnotationSurface>()));
        try
        {
            owner.ShowOnDisplay();
            other.ShowOnDisplay();
            var area = left with { Width = 760 };
            owner.ShowActions(area);
            owner.BeginAnnotation(editor, area, true);
            other.BeginAnnotation(editor, area, false);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            other.Activate();
            Pump();
            var a = View(owner);
            var b = View(other);
            Assert.True(b.Focus());
            Assert.True(Press(b, Key.E).Handled);
            Pump();
            Assert.Same(b, Keyboard.FocusedElement);
            editor.ToolButton(MarkTool.Polyline).IsChecked = true;
            editor.BeginAt(b, new(570, 150), default, 1);
            Assert.True(Press(b, Key.Tab).Handled);
            Pump();
            Assert.True(editor.Workspace.IsKeyboardFocusWithin);
            var tool = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
            Assert.Same(owner, Window.GetWindow(tool));
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.True(editor.Edge.Focus());
            Press(editor.Edge, Key.Back);
            Assert.NotNull(b.Preview);
            Assert.Equal(new Point(570, 150), b.Preview.Points[0]);
            Assert.True(tool.Focus());
            var hover = new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent };
            a.RaiseEvent(hover);
            var cursor = hover.GetPosition(a);
            Assert.Same(a.Preview, b.Preview);
            Assert.Equal(new Point(Math.Clamp(cursor.X, 0, a.Width), Math.Clamp(cursor.Y, 0, a.Height)),
                b.Preview!.Points[1]);
            Assert.True(Press(tool, Key.E).Handled);
            Pump();
            Assert.Same(b, Keyboard.FocusedElement);
            Assert.True(Press(b, Key.Escape).Handled);
            Assert.Null(b.Preview);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            Assert.False(editor.Layer.CanUndo);
            Assert.Equal(0, outputs);
            var keyboard = StartWithSpace(b);
            Assert.Same(other, Window.GetWindow(keyboard));
            Assert.Empty(a.Children);
            Assert.InRange((Assert.Single(b.Preview!.Points) - new Point(570, 150)).Length, 0, 1);
            Assert.True(Press(keyboard, Key.Escape).Handled);
            Assert.False(editor.Layer.CanUndo);
            var field = Start(editor, b, new(755, 80));
            Assert.Same(other, Window.GetWindow(field));
            Compose(editor, field);
            Assert.Contains(Ui.Chinese ? "编号和说明" : "step and caption", editor.CompletionHint.Text);
            Assert.Empty(a.Children);
            Assert.Same(a.Preview, b.Preview);
            Assert.True(b.Preview!.Bounds.Right <= 760.01);
            Assert.InRange(Canvas.GetLeft(field), 380, 759);
            Assert.False(Press(field, Key.E).Handled);
            Assert.Equal(Visibility.Visible, editor.HeaderScroll.Visibility);
            Assert.True(Press(field, Key.Enter).Handled);
            Assert.Equal(0, outputs);
            Assert.Contains(Ui.Chinese ? "完成并复制" : "finishes and copies", editor.CompletionHint.Text);
            Assert.True(editor.IsEnabled);
            owner.Activate();
            Pump();
            var next = Start(editor, a, new(100, 90));
            Assert.Equal(2, b.Preview!.Number);
            Assert.True(Press(next, Key.Escape).Handled);
            Assert.True(owner.IsVisible);
            Assert.Null(b.Preview);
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

    [Fact]
    public Task PinOutputIncludesPendingNumberAndNeverRendersTheField() => StaThread.Run(() =>
    {
        BitmapSource? rendered = null;
        CaptureAction? unexpected = null;
        var pins = new PinWindows
        {
            CopyImage = (image, _) => { rendered = image; return Task.CompletedTask; },
            Output = (action, _) => unexpected = action
        };
        try
        {
            var pin = pins.Add(new Whiteboard(320, 180, false).Create(), NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            var viewport = (ScrollViewer)((Grid)((Grid)pin.Content).Children[0]).Children[0];
            var view = Assert.IsType<AnnotationSurface>(Assert.IsType<Viewbox>(viewport.Content).Child);
            editor.ToolButton(MarkTool.Number).IsChecked = true;
            pin.Activate();
            Pump();
            var field = Start(editor, view, new(50, 50));
            Assert.Same(pin, Window.GetWindow(field));
            Compose(editor, field);
            Assert.True(Press(field, Key.Escape).Handled);
            Assert.Contains(Ui.Chinese ? "应用到当前贴图" : "applies changes to this pin", editor.CompletionHint.Text);
            Assert.True(editor.IsVisible);
            Assert.False(editor.Layer.CanUndo);
            field = Start(editor, view, new(50, 50));
            Assert.False(Press(field, Key.E).Handled);
            var step = view.Preview!;
            editor.Dispatcher.InvokeAsync(() => editor.CopyCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            var limit = DateTime.UtcNow.AddSeconds(8);
            while (rendered == null && unexpected == null && DateTime.UtcNow < limit) Pump();
            Assert.Null(unexpected);
            Assert.NotNull(rendered);
            Assert.Empty(view.Children);
            Assert.True(editor.IsVisible);
            Assert.Same(step, editor.Layer.Hit(new(50, 50)));
            var pixel = new byte[4];
            rendered.CopyPixels(new Int32Rect(42, 50, 1, 1), pixel, 4, 0);
            Assert.False(pixel.All(v => v == 255));
            rendered.CopyPixels(new Int32Rect(70, 50, 1, 1), pixel, 4, 0);
            Assert.All(pixel, v => Assert.Equal(255, v));
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(editor.Layer.CanUndo);
        }
        finally { pins.CloseAll(); }
    });
}
