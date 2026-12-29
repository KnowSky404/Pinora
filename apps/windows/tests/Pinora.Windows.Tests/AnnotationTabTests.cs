using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationTabTests
{
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static bool Preview(UIElement source, Key key)
    {
        Assert.Same(source, Keyboard.FocusedElement);
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        source.RaiseEvent(e);
        Pump();
        return e.Handled;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PinCanvasTabsToFirstAvailableCommandThenPropertiesAndBack(bool disableFirst) => StaThread.Run(() =>
    {
        int outputs = 0;
        var pins = new PinWindows { Output = (_, _) => outputs++ };
        try
        {
            var source = new Whiteboard(320, 180, false).Create();
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            editor.ToolButton(MarkTool.Rectangle).IsChecked = true;
            if (disableFirst) editor.CancelCommand.IsEnabled = false;
            Assert.True(pin.Activate());
            Pump();
            editor.FocusDrawing();
            var canvas = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
            Assert.Same(pin, Window.GetWindow(canvas));
            Assert.True(Preview(canvas, Key.Tab));
            var first = editor.Commands.Children.OfType<Control>()
                .First(c => c.IsVisible && c.IsEnabled && c.Focusable && c.IsTabStop);
            Assert.Same(first, Keyboard.FocusedElement);
            Assert.True(editor.IsActive);

            // Let WPF choose every subsequent tab stop, including collapsed toolbar layouts.
            Assert.True(editor.Stroke.IsVisible);
            var visited = new HashSet<UIElement>();
            while (!editor.Stroke.IsKeyboardFocused)
            {
                var current = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
                Assert.True(visited.Add(current), "Tab order wrapped before reaching line width.");
                Assert.True(current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            }
            Assert.True(Preview(editor.Stroke, Key.E));
            Assert.False(editor.HeaderScroll.IsVisible);
            Assert.True(pin.IsActive);
            Assert.Same(canvas, Keyboard.FocusedElement);
            Assert.True(editor.IsVisible);
            Assert.False(editor.Layer.CanUndo);
            Assert.Same(source, pin.Snapshot().Image);
            Assert.Equal(0, outputs);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task StandaloneCanvasLeavesTabToWpf() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(320, 180, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            Pump();
            editor.FocusDrawing();
            var canvas = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Assert.False(Preview(canvas, Key.Tab));
            Assert.Same(canvas, Keyboard.FocusedElement);
            Assert.True(canvas.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.NotSame(canvas, Keyboard.FocusedElement);
            Assert.True(editor.IsKeyboardFocusWithin);
        }
        finally { editor.Close(); }
    });
}
