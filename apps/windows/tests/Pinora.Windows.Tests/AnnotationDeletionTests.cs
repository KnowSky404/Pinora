using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationDeletionTests
{
    [Theory]
    [InlineData("zh-CN", Key.Back, true)]
    [InlineData("en-US", Key.Delete, true)]
    [InlineData("en-US", Key.Back, false)]
    [InlineData("zh-CN", Key.Delete, false)]
    public Task EditingAnEffectCannotRemoveItOrCopyTheUnmaskedImage(string locale, Key key, bool slider) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var display = new PixelRect(work.X, work.Y, 760, 420);
        var data = new byte[display.Width * display.Height * 4];
        new Random(42).NextBytes(data);
        var source = BitmapSource.Create(display.Width, display.Height, 96, 96, PixelFormats.Bgr32, null, data, display.Width * 4);
        source.Freeze();
        var overlay = new OverlayWindow(display, source);
        var outputs = new List<(CaptureAction Action, BitmapSource Image)>();
        var editor = new EditorWindow(source, (action, bitmap, _) =>
        {
            outputs.Add((action, bitmap));
            return Task.FromResult(false);
        });
        try
        {
            overlay.ShowOnDisplay();
            overlay.ShowActions(display);
            overlay.BeginAnnotation(editor, display, true);
            Assert.True(overlay.Activate());
            var layer = editor.Layer;
            var apply = layer.ApplyEffect(MarkTool.Mosaic, new Rect(4, 4, 48, 48), 8, false, default);
            StaThread.Until(() => apply.IsCompleted);
            apply.GetAwaiter().GetResult();
            var point = new Point(18, 18);
            var mask = layer.Hit(point);
            Assert.NotNull(mask);
            var expected = Render(layer);
            Assert.NotEqual(Patch(source), Patch(expected));

            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(point);
            editor.SelectionBar.UpdateLayout();
            Control input = slider ? editor.EditEffectSize : editor.EditEllipse;
            Assert.True(input.Focus());
            if (slider) editor.EditEffectSize.Value = 10;
            else editor.EditEllipse.IsChecked = true;
            Press(key);
            // Enter on the slider must never fall through to the capture's copy command.
            if (slider) Press(Key.Enter);
            StaThread.Until(() => editor.IsEnabled);
            Assert.DoesNotContain(outputs, output => Patch(output.Image).SequenceEqual(Patch(source)));
            Assert.Empty(outputs);
            Assert.Same(mask, layer.Hit(point));
            Assert.Same(input, Keyboard.FocusedElement);
            Assert.Equal(slider ? 10 : 8, editor.EditEffectSize.Value);
            Assert.Equal(!slider, editor.EditEllipse.IsChecked);
            Assert.False(layer.CanRedo);
            Press(Key.Escape);
            Assert.Same(mask, layer.Hit(point));
            editor.FocusDrawing();
            Press(Key.Enter);
            StaThread.Until(() => editor.IsEnabled && outputs.Count > 0);
            var output = Assert.Single(outputs);
            Assert.Equal(CaptureAction.Copy, output.Action);
            Assert.Equal(Patch(expected), Patch(output.Image));
        }
        finally
        {
            editor.Close();
            overlay.EndAnnotation();
            overlay.Close();
        }
    });

    [Theory]
    [InlineData(Key.Back)]
    [InlineData(Key.Delete)]
    public Task DeleteRequiresCanvasFocusButExplicitActionsStillWork(Key key) => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(640, 320, false).Create(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var rect = layer.Create(MarkTool.Rectangle, [new(10, 10), new(80, 80)], Brushes.Black, 4, "");
            layer.Add(rect.Tool, rect);
            var point = new Point(40, 10);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(point);
            editor.UpdateLayout();
            Assert.True(editor.EditAngle.Focus());
            Assert.False(editor.EditAngle.IsDropDownOpen);
            Press(key);
            Assert.Same(editor.EditAngle, Keyboard.FocusedElement);
            Assert.Same(rect, layer.Hit(point));
            editor.FocusDrawing();
            Press(key);
            Assert.Null(layer.Hit(point));
            Click(editor.Undo);
            Assert.Same(rect, layer.Hit(point));
            editor.SelectAt(point);
            Click(editor.DeleteMark);
            Assert.Null(layer.Hit(point));
            Click(editor.Undo);
            Assert.Same(rect, layer.Hit(point));
            Click(editor.Undo);
            Assert.Null(layer.Hit(point));
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(Key.Delete)]
    [InlineData(Key.Back)]
    public Task PinToolbarCannotRemoveOrCommitTheDraftMask(Key key) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var source = new Whiteboard(480, 260, false).Create();
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var apply = layer.ApplyEffect(MarkTool.Blur, new Rect(4, 4, 48, 48), 4, false, default);
            StaThread.Until(() => apply.IsCompleted);
            apply.GetAwaiter().GetResult();
            var point = new Point(18, 18);
            var mask = layer.Hit(point);
            Assert.NotNull(mask);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(point);
            editor.UpdateLayout();
            Assert.True(editor.EditEffectSize.Focus());
            Press(key);
            Press(Key.Enter);
            StaThread.Until(() => editor.IsEnabled);
            Assert.True(editor.IsVisible && !editor.Accepted);
            Assert.Same(editor.EditEffectSize, Keyboard.FocusedElement);
            Assert.Same(mask, layer.Hit(point));
            Assert.Same(source, pin.Snapshot().Image);
            Assert.True(pin.Activate());
            editor.FocusDrawing();
            Press(key);
            Assert.Null(layer.Hit(point));
            Click(editor.Undo);
            Assert.Same(mask, layer.Hit(point));
        }
        finally { pins.CloseAll(); }
    });

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Press(Key key)
    {
        var target = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(e);
        if (e.Handled) return;
        e.RoutedEvent = Keyboard.KeyDownEvent;
        target.RaiseEvent(e);
    }

    private static BitmapSource Render(AnnotationLayer layer)
    {
        var task = layer.FlattenAsync(default);
        StaThread.Until(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private static byte[] Patch(BitmapSource image)
    {
        var result = new byte[16 * 16 * 3];
        new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0).CopyPixels(new Int32Rect(10, 10, 16, 16), result, 16 * 3, 0);
        return result;
    }
}
