using System.Diagnostics;
using System.Globalization;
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
public sealed class AnnotationFocusTests
{
    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", true)]
    public Task SliderEnterCannotCopyAnUnfinishedCapture(string locale, bool effect) =>
        CheckCapture(locale, editor => CheckSlider(editor, effect));

    [Fact]
    public Task ExportFieldLeavesTheDraftUntilExplicitCanvasKeys() => CheckCapture("zh-CN", editor =>
    {
        editor.ToolButton(MarkTool.Polyline).IsChecked = true;
        editor.Vertex(new(10, 40), false);
        editor.Vertex(new(90, 40), false);
        editor.Vertex(new(90, 90), false);
        editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        editor.ExportOptions.UpdateLayout();
        Assert.True(editor.Edge.Focus());
        Enter(editor, editor.Edge);
        Assert.False(editor.Layer.CanUndo);

        editor.FocusDrawing();
        var canvas = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
        var back = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(canvas)!, 0, Key.Back)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        canvas.RaiseEvent(back);
        Assert.True(back.Handled);
        Enter(editor, canvas);
        var line = editor.Layer.Hit(new(50, 40), 2);
        Assert.NotNull(line);
        Assert.Equal(2, line.Points.Length);
        Assert.Null(editor.Layer.Hit(new(90, 80), 2));
    });

    private static Task CheckCapture(string locale, Action<EditorWindow> check) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var display = new PixelRect(work.X, work.Y, 760, 420);
        var source = new Whiteboard(display.Width, display.Height, false).Create();
        var overlay = new OverlayWindow(display, source);
        var outputs = new List<CaptureAction>();
        var editor = new EditorWindow(source, (action, _, _) =>
        {
            outputs.Add(action);
            return Task.FromResult(true);
        });
        try
        {
            overlay.ShowOnDisplay();
            overlay.ShowActions(display);
            overlay.BeginAnnotation(editor, display, true);
            Assert.True(overlay.Activate());
            check(editor);
            Assert.Empty(outputs);
            editor.FocusDrawing();
            Enter(editor, Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement));
            Assert.Equal(CaptureAction.Copy, Assert.Single(outputs));
            Assert.True(editor.Accepted);
        }
        finally
        {
            if (!editor.Accepted) editor.Close();
            overlay.EndAnnotation();
            overlay.Close();
        }
    });

    [Theory]
    [InlineData("en-US", false)]
    [InlineData("zh-CN", true)]
    public Task SliderEnterCannotApplyAnUnfinishedPin(string locale, bool effect) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var source = new Whiteboard(320, 180, false).Create();
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            Assert.True(editor.Activate());
            editor.Layer.Add(MarkTool.Redact, editor.Layer.Create(MarkTool.Redact,
                [new(10, 10), new(60, 60)], Brushes.Black, 2, ""));
            CheckSlider(editor, effect);
            Assert.Same(source, pin.Snapshot().Image);
            Assert.True(pin.Activate());
            editor.FocusDrawing();
            Enter(editor, Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement));
            Assert.True(editor.Accepted && !editor.IsVisible);
            Assert.NotSame(source, pin.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

    private static void CheckSlider(EditorWindow editor, bool effect)
    {
        editor.ToolButton(effect ? MarkTool.Mosaic : MarkTool.Rectangle).IsChecked = true;
        editor.Commands.UpdateLayout();
        var slider = effect ? editor.EffectSize : editor.Stroke;
        Assert.True(slider.Focus());
        Enter(editor, slider);
        Assert.False(editor.Accepted);
        Assert.Same(slider, Keyboard.FocusedElement);
    }

    private static void Enter(EditorWindow editor, UIElement target)
    {
        target.Dispatcher.Invoke(() =>
        {
            Assert.Same(target, Keyboard.FocusedElement);
            Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(key);
            if (key.Handled) return;
            key.RoutedEvent = Keyboard.KeyDownEvent;
            target.RaiseEvent(key);
        }, DispatcherPriority.Normal);

        // Finish disables the editor before awaiting rendering. Drain that work before checking outputs.
        var elapsed = Stopwatch.StartNew();
        do
        {
            target.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5));
        } while (!editor.IsEnabled);
    }
}
