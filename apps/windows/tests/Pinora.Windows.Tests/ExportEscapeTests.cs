using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
public sealed class ExportEscapeTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void OpenExport(EditorWindow editor)
    {
        Click(editor.ExportButton);
        editor.ExportOptions.UpdateLayout();
        Assert.True(editor.ExportOptions.IsVisible);
    }

    private static KeyEventArgs Escape(UIElement target, RoutedEvent? phase = null)
    {
        Assert.Same(target, Keyboard.FocusedElement);
        Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, Key.Escape)
            { RoutedEvent = phase ?? Keyboard.PreviewKeyDownEvent, Source = target };
        if (phase == null) target.RaiseEvent(key);
        else InputManager.Current.ProcessInput(key);
        return key;
    }

    private static Task Check(bool inline, Action<EditorWindow, AnnotationSurface,
        List<(CaptureAction Action, BitmapSource Image)>> verify) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, 760, 420);
        var source = new Whiteboard(area.Width, area.Height, false).Create();
        var outputs = new List<(CaptureAction, BitmapSource)>();
        var editor = new EditorWindow(source, (action, image, _) =>
        {
            outputs.Add((action, image));
            return Task.FromResult(true);
        });
        var overlay = inline ? new OverlayWindow(area, source) : null;
        bool closed = false;
        editor.Closed += (_, _) => closed = true;
        try
        {
            if (overlay != null)
            {
                overlay.ShowOnDisplay();
                overlay.ShowActions(area);
                overlay.BeginAnnotation(editor, area, true);
                Assert.True(overlay.Activate());
            }
            else
            {
                editor.Show();
                Assert.True(editor.Activate());
            }
            editor.FocusDrawing();
            verify(editor, Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement), outputs);
            Assert.Equal(editor.Accepted, closed);
        }
        finally
        {
            if (!closed) editor.Close();
            overlay?.EndAnnotation();
            overlay?.Close();
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EscapeReturnsEveryOutputFieldToCanvasBeforeExplicitCopy(bool inline) =>
        Check(inline, (editor, canvas, outputs) =>
        {
            var layer = editor.Layer;
            var cover = layer.Create(MarkTool.Redact, [new(10, 10), new(60, 60)], Brushes.Black, 2, "");
            layer.Add(cover.Tool, cover);
            OpenExport(editor);
            (Control Field, string Value)[] settings =
            [
                (editor.Radius, "7"), (editor.Edge, "2"), (editor.Shadow, "3"), (editor.Strength, "64"),
                (editor.EdgeColor, "#123456"), (editor.ShadowColor, "#102030"), (editor.Matte, "#FFEEDD")
            ];
            foreach (var (field, value) in settings)
            {
                if (field is HexColorField color) color.FocusInput();
                else Assert.True(field.Focus());
                var input = Assert.IsType<TextBox>(Keyboard.FocusedElement);
                Assert.True(field.IsKeyboardFocusWithin);
                input.Text = value;
                var first = Escape(input, Keyboard.PreviewKeyDownEvent);
                Assert.True(first.Handled);
                Assert.False(first.IsRepeat);
                var held = Escape(canvas, Keyboard.PreviewKeyDownEvent);
                Assert.True(held.IsRepeat && held.Handled);
                Escape(canvas, Keyboard.PreviewKeyUpEvent);
                Assert.Equal(value, input.Text);
                Assert.True(editor.ExportOptions.IsVisible);
                Assert.Same(cover, layer.Hit(new(30, 30)));
                Assert.True(layer.CanUndo);
                Assert.False(layer.CanRedo);
                Assert.Empty(outputs);
            }

            Click(editor.CopyCommand);
            StaThread.Until(() => editor.IsEnabled);
            Assert.True(editor.Accepted);
            var output = Assert.Single(outputs);
            Assert.Equal(CaptureAction.Copy, output.Action);
            var pixel = new byte[4];
            output.Image.CopyPixels(new Int32Rect(30, 30, 1, 1), pixel, 4, 0);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
            output.Image.CopyPixels(new Int32Rect(90, 90, 1, 1), pixel, 4, 0);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixel);
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task OnlyAFreshCanvasEscapeDiscardsPolyline(bool inline, bool ink) => Check(inline, (editor, canvas, outputs) =>
    {
        editor.ToolButton(MarkTool.Polyline).IsChecked = true;
        Point[] vertices = [new(10, 40), new(90, 40), new(90, 120)];
        foreach (var point in vertices) editor.Vertex(point, false);
        if (ink) FocusInk(editor);
        else
        {
            OpenExport(editor);
            editor.Matte.FocusInput();
        }
        var input = Assert.IsType<TextBox>(Keyboard.FocusedElement);
        Assert.True(Escape(input).Handled);
        Assert.Equal(vertices, canvas.Preview?.Points);
        Assert.False(editor.Layer.CanUndo);
        Assert.True(Escape(canvas).Handled);
        Assert.Null(canvas.Preview);
        Assert.False(editor.Layer.CanUndo);
        Assert.Empty(outputs);
    });

    [Fact]
    public Task InvalidInputSurvivesBlockedFocusAndCanBeCorrected() => Check(false, (editor, canvas, outputs) =>
    {
        OpenExport(editor);
        Assert.True(editor.Edge.Focus());
        editor.Edge.Text = "-1";
        canvas.Focusable = false;
        Assert.True(Escape(editor.Edge).Handled);
        Assert.Same(editor.Edge, Keyboard.FocusedElement);
        canvas.Focusable = true;
        Assert.True(Escape(editor.Edge).Handled);
        Assert.Same(canvas, Keyboard.FocusedElement);
        Assert.Equal("-1", editor.Edge.Text);
        Click(editor.CopyCommand);
        Assert.Equal(Ui.CheckOutputStyleUseRRGGBBRadius, editor.Status.Text);
        Assert.True(editor.Edge.Focus());
        editor.Edge.Text = "0";
        Assert.Empty(outputs);
        Click(editor.CopyCommand);
        StaThread.Until(() => editor.IsEnabled);
        Assert.True(editor.Accepted);
        var output = Assert.Single(outputs);
        Assert.Equal(CaptureAction.Copy, output.Action);
        Assert.Equal((760, 420), (output.Image.PixelWidth, output.Image.PixelHeight));
    });

    [Fact]
    public Task EscapeReturnsToTheOtherCanvasEvenAfterCanceledOutput() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var left = new PixelRect(work.X, work.Y, 380, 320);
        var area = left with { Width = 760 };
        var frame = new Whiteboard(left.Width, left.Height, false).Create();
        var owner = new OverlayWindow(left, frame);
        var other = new OverlayWindow(left with { X = left.Right }, frame);
        var outputs = new List<BitmapSource>();
        var editor = new EditorWindow(new Whiteboard(area.Width, area.Height, false).Create(), (_, image, _) =>
        {
            outputs.Add(image);
            return Task.FromResult(false);
        });
        try
        {
            owner.ShowOnDisplay();
            other.ShowOnDisplay();
            owner.ShowActions(area);
            owner.BeginAnnotation(editor, area, true);
            other.BeginAnnotation(editor, area, false);
            var layer = editor.Layer;
            var cover = layer.Create(MarkTool.Redact, [new(500, 80), new(580, 160)], Brushes.Black, 2, "");
            layer.Add(cover.Tool, cover);
            var canvas = Assert.Single(((Grid)other.Content).Children.OfType<Canvas>()
                .SelectMany(c => c.Children.OfType<AnnotationSurface>()));
            // A click in the empty part of the second view makes it the active drawing surface.
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            Assert.True(other.Activate());
            editor.BeginAt(canvas, new(650, 200), default, 1);
            Assert.Same(canvas, Keyboard.FocusedElement);
            Assert.True(owner.Activate());
            Assert.True(editor.ExportButton.Focus());
            Assert.True(editor.Workspace.IsKeyboardFocusWithin);
            OpenExport(editor);
            for (int pass = 1; pass <= 2; pass++)
            {
                Assert.True(editor.Radius.Focus());
                editor.Radius.Text = pass.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(Escape(editor.Radius, Keyboard.PreviewKeyDownEvent).Handled);
                var held = Escape(canvas, Keyboard.PreviewKeyDownEvent);
                Assert.True(held.IsRepeat && held.Handled);
                Escape(canvas, Keyboard.PreviewKeyUpEvent);
                Assert.Equal(pass - 1, outputs.Count);
                Click(editor.CopyCommand);
                StaThread.Until(() => editor.IsEnabled);
                Assert.False(editor.Accepted);
                Assert.Same(canvas, Keyboard.FocusedElement);
                Assert.Same(cover, layer.Hit(new(540, 120)));
                Assert.Equal(pass, outputs.Count);
                var sample = new byte[4];
                outputs[^1].CopyPixels(new Int32Rect(540, 120, 1, 1), sample, 4, 0);
                Assert.Equal(new byte[] { 0, 0, 0, 255 }, sample);
            }
        }
        finally
        {
            editor.Close();
            other.EndAnnotation();
            owner.EndAnnotation();
            other.Close();
            owner.Close();
        }
    });

    private static TextBox FocusInk(EditorWindow editor)
    {
        editor.UseCustomColor.IsChecked = true;
        editor.HeaderScroll.UpdateLayout();
        editor.CustomColor.FocusInput();
        Assert.True(editor.CustomColor.IsKeyboardFocusWithin);
        return Assert.IsType<TextBox>(Keyboard.FocusedElement);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InkEscapeKeepsRedactionUntilExplicitCopy(bool inline) => Check(inline, (editor, canvas, outputs) =>
    {
        CheckInkCopy(editor, canvas, outputs);
        Assert.True(editor.Accepted);
    });

    [Fact]
    public Task InkEscapeOnPinReturnsToItsCanvasWithoutApplyingChanges() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var source = new Whiteboard(320, 180, false).Create();
        var outputs = new List<(CaptureAction Action, BitmapSource Image)>();
        var pins = new PinWindows
        {
            CopyImage = (image, _) => { outputs.Add((CaptureAction.Copy, image)); return Task.CompletedTask; },
            Output = (action, image) => outputs.Add((action, image))
        };
        try
        {
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            Assert.True(pin.Activate());
            editor.FocusDrawing();
            var canvas = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
            Assert.True(editor.Activate());
            CheckInkCopy(editor, canvas, outputs);
            Assert.True(editor.IsVisible && !editor.Accepted);
            Assert.Same(source, pin.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

    private static void CheckInkCopy(EditorWindow editor, AnnotationSurface canvas,
        List<(CaptureAction Action, BitmapSource Image)> outputs)
    {
        var layer = editor.Layer;
        var cover = layer.Create(MarkTool.Redact, [new(10, 10), new(60, 60)], Brushes.Black, 2, "");
        layer.Add(cover.Tool, cover);
        editor.ToolButton(MarkTool.Rectangle).IsChecked = true;
        var input = FocusInk(editor);
        input.Text = "#0177AA";
        var first = Escape(input, Keyboard.PreviewKeyDownEvent);
        Assert.True(first.Handled && !first.IsRepeat);
        var held = Escape(canvas, Keyboard.PreviewKeyDownEvent);
        Assert.True(held.Handled && held.IsRepeat);
        Escape(canvas, Keyboard.PreviewKeyUpEvent);
        Assert.True(editor.UseCustomColor.IsChecked);
        Assert.True(editor.ToolButton(MarkTool.Rectangle).IsChecked);
        Assert.Equal("#0177AA", input.Text);
        Assert.Same(cover, layer.Hit(new(30, 30)));
        Assert.True(layer.CanUndo);
        Assert.Empty(outputs);

        Click(editor.CopyCommand);
        StaThread.Until(() => editor.IsEnabled);
        var output = Assert.Single(outputs);
        Assert.Equal(CaptureAction.Copy, output.Action);
        var pixel = new byte[4];
        output.Image.CopyPixels(new Int32Rect(30, 30, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InkEscapeKeepsAnInvalidDraftUntilCanvasInput(bool inline) => Check(inline, (editor, canvas, outputs) =>
    {
        editor.ToolButton(MarkTool.Polyline).IsChecked = true;
        Point[] points = [new(10, 40), new(90, 40), new(90, 120)];
        foreach (var point in points) editor.Vertex(point, false);
        var input = FocusInk(editor);
        input.Text = "#oops";
        canvas.Focusable = false;
        Assert.True(Escape(input).Handled);
        Assert.Same(input, Keyboard.FocusedElement);
        Assert.Equal(points, canvas.Preview?.Points);
        canvas.Focusable = true;
        Assert.True(Escape(input).Handled);
        Assert.Same(canvas, Keyboard.FocusedElement);
        Assert.Equal("#oops", input.Text);
        Assert.Equal(points, canvas.Preview?.Points);
        Assert.False(editor.Layer.CanUndo);

        void Enter()
        {
            Assert.Same(canvas, Keyboard.FocusedElement);
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(canvas)!, 0, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            canvas.RaiseEvent(key);
            Assert.True(key.Handled);
        }
        Enter();
        Assert.False(editor.CustomColor.IsValid);
        Assert.Equal(Ui.InvalidHexColor, input.ToolTip);
        Assert.Same(input, Keyboard.FocusedElement);
        input.Text = "#0177AA";
        Assert.True(Escape(input).Handled);
        Assert.Equal(points, canvas.Preview?.Points);
        Enter();
        var line = editor.Layer.Hit(new(50, 40), 2);
        Assert.NotNull(line);
        Assert.Equal(points, line.Points);
        Assert.Equal(Color.FromRgb(1, 119, 170), Assert.IsType<SolidColorBrush>(line.Appearance!.Color).Color);
        Assert.Empty(outputs);
    });

    [Fact]
    public Task CompositionAndColorPickerKeepFirstEscape() => Check(false, (editor, canvas, outputs) =>
    {
        OpenExport(editor);
        CheckColorPicker(editor, canvas, editor.EdgeColor);
        Assert.Empty(outputs);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InkEscapeWaitsForCompositionAndPicker(bool inline) => Check(inline, (editor, canvas, outputs) =>
    {
        editor.ToolButton(MarkTool.Line).IsChecked = true;
        FocusInk(editor);
        CheckColorPicker(editor, canvas, editor.CustomColor);
        Assert.Empty(outputs);
    });

    private static void CheckColorPicker(EditorWindow editor, AnnotationSurface canvas, HexColorField color)
    {
        color.FocusInput();
        var input = Assert.IsType<TextBox>(Keyboard.FocusedElement);
        var composition = new TextComposition(InputManager.Current, input, "拼", TextCompositionAutoComplete.Off);
        void Raise(RoutedEvent phase) => input.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            { RoutedEvent = phase });
        Raise(TextCompositionManager.PreviewTextInputStartEvent);
        Assert.False(Escape(input).Handled);
        Assert.Same(input, Keyboard.FocusedElement);
        Raise(TextCompositionManager.PreviewTextInputEvent);
        Assert.True(Escape(input).Handled);
        Assert.Same(canvas, Keyboard.FocusedElement);

        var layout = Assert.IsType<StackPanel>(color.Content);
        var button = Assert.Single(layout.Children.OfType<Button>());
        var popup = Assert.Single(layout.Children.OfType<Popup>());
        var original = color.Text;
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Click(button);
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(popup.IsOpen);
        var options = Assert.IsType<StackPanel>(Assert.IsType<Border>(popup.Child).Child);
        var slider = options.Children.OfType<Slider>().First();
        Assert.True(slider.Focus());
        slider.Value = 40;
        Assert.NotEqual(original, color.Text);
        Assert.True(Escape(slider).Handled);
        Assert.False(popup.IsOpen);
        Assert.Equal(original, color.Text);
        Assert.Same(button, Keyboard.FocusedElement);
    }
}
