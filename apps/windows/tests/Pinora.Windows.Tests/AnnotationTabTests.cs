using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationTabTests
{
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static bool Preview(UIElement source, Key key, ModifierKeys modifier = ModifierKeys.None,
        RoutedEvent? inputEvent = null, bool repeat = false)
    {
        Assert.Same(source, Keyboard.FocusedElement);
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, 0, key)
            { RoutedEvent = inputEvent ?? Keyboard.PreviewKeyDownEvent };
        if (modifier == ModifierKeys.None) source.RaiseEvent(e);
        else
        {
            // Change only the test thread's key state and restore it before pumping WPF.
            var original = new byte[256];
            Assert.True(GetKeyboardState(original));
            var state = new byte[256];
            if (modifier == ModifierKeys.Shift) state[0x10] = state[0xA0] = 0x80;
            else state[0x11] = state[0xA2] = 0x80;
            try
            {
                Assert.True(SetKeyboardState(state));
                Assert.Equal(modifier, Keyboard.Modifiers);
                if (inputEvent == null) source.RaiseEvent(e);
                else
                {
                    e.Source = source;
                    InputManager.Current.ProcessInput(e);
                    Assert.Equal(repeat, e.IsRepeat);
                }
            }
            finally { Assert.True(SetKeyboardState(original)); }
        }
        Pump();
        return e.Handled;
    }

    [Fact]
    public Task ReverseTabAndCtrlCCopyTheRedactionWithoutRecordingOrApplyingIt() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var copies = new List<BitmapSource>();
        var outputs = new List<CaptureAction>();
        var pins = new PinWindows
        {
            CopyImage = (image, _) => { copies.Add(image); return Task.CompletedTask; },
            Output = (action, _) => outputs.Add(action)
        };
        try
        {
            var source = new Whiteboard(320, 180, false).Create();
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            editor.Layer.Add(MarkTool.Redact, editor.Layer.Create(MarkTool.Redact,
                [new(10, 10), new(50, 50)], Brushes.Black, 2, ""));
            Assert.True(pin.Activate());
            editor.FocusDrawing();
            var canvas = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
            if (editor.HeaderScroll.IsVisible) Assert.True(Preview(canvas, Key.E));
            Assert.True(Preview(canvas, Key.Tab, ModifierKeys.Shift));
            Assert.Same(editor.CopyCommand, Keyboard.FocusedElement);
            Assert.Empty(copies);
            Assert.True(Preview(editor.CopyCommand, Key.E));
            Assert.True(Preview(canvas, Key.C, ModifierKeys.Control));
            StaThread.Until(() => editor.IsEnabled);
            var pixel = new byte[4];
            Assert.Single(copies).CopyPixels(new Int32Rect(30, 30, 1, 1), pixel, 4, 0);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
            Assert.Empty(outputs);
            Assert.True(editor.IsVisible);
            editor.Close();
            Assert.Same(source, pin.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(Key.C, false)]
    [InlineData(Key.C, true)]
    [InlineData(Key.S, false)]
    public Task HeldOutputKeyDoesNotResubmitAfterReturningToTheCanvas(Key key, bool failFirst) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var attempts = new List<CaptureAction>();
        var pins = new PinWindows
        {
            CopyImage = (_, _) =>
            {
                attempts.Add(CaptureAction.Copy);
                return failFirst && attempts.Count == 1
                    ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;
            },
            Output = (action, _) => attempts.Add(action)
        };
        try
        {
            var source = new Whiteboard(320, 180, false).Create();
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            Assert.True(pin.Activate());
            editor.FocusDrawing();
            var canvas = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
            var expected = key == Key.C ? CaptureAction.Copy : CaptureAction.Save;
            void Down(bool repeat)
            {
                Assert.True(Preview(canvas, key, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent, repeat));
                StaThread.Until(() => editor.IsEnabled);
                Assert.Same(canvas, Keyboard.FocusedElement);
            }
            void Up() => Preview(canvas, key, ModifierKeys.Control, Keyboard.PreviewKeyUpEvent);

            Down(false);
            Assert.Equal(expected, Assert.Single(attempts));
            Down(true);
            Down(true);
            Assert.Equal(expected, Assert.Single(attempts));
            Up();
            Down(false);
            Up();
            Assert.Equal(new[] { expected, expected }, attempts);
            Assert.True(editor.IsVisible && !editor.Accepted);
            Assert.Same(source, pin.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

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
