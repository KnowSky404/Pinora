using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using static Pinora.Windows.Tests.CommandKeyInput;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class CommandReleaseTests
{
    // WPF forgets the previous key on any key-up. Reproduce the event sequence
    // before the user lifts the command key, with no global input or real output.
    private static UIElement Target => Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HeldEscapeDoesNotDiscardTheRedactionAfterFocusOrShiftChanges(bool fromField) => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(760, 420, false).Create(), (_, _, _) => throw new InvalidOperationException());
        bool closed = false;
        editor.Closed += (_, _) => closed = true;
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var cover = layer.Create(MarkTool.Redact, [new(10, 10), new(60, 60)], Brushes.Black, 2, "");
            layer.Add(cover.Tool, cover);
            editor.FocusDrawing();
            var canvas = Assert.IsType<AnnotationSurface>(Target);
            if (fromField)
            {
                editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                editor.ExportOptions.UpdateLayout();
                Assert.True(editor.Radius.Focus());
                Send(Target, Key.Escape, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
                Assert.False(closed);
                Assert.Same(canvas, Target);
                Send(Target, Key.LeftShift, ModifierKeys.Shift, Keyboard.PreviewKeyDownEvent, Key.Escape);
                Send(Target, Key.LeftShift, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, Key.Escape);
            }
            else ReleaseShift(Key.Escape);

            Assert.False(closed);
            RepeatThenRelease(Key.Escape);
            Assert.False(closed);
            Assert.Same(canvas, Target);
            Assert.Same(cover, layer.Hit(new Point(32, 24)));
            Assert.True(layer.CanUndo);

            Press(Key.Escape);
            Assert.True(closed);
            Assert.False(editor.Accepted);
        }
        finally { if (!closed) editor.Close(); }
    });

    private static void ReleaseShift(Key command, ModifierKeys remaining = ModifierKeys.None)
    {
        var modifiers = remaining | ModifierKeys.Shift;
        if (remaining == ModifierKeys.Control)
            Send(Target, Key.LeftCtrl, remaining, Keyboard.PreviewKeyDownEvent);
        Send(Target, Key.LeftShift, modifiers, Keyboard.PreviewKeyDownEvent);
        Send(Target, command, modifiers, Keyboard.PreviewKeyDownEvent);
        Send(Target, Key.LeftShift, remaining, Keyboard.PreviewKeyUpEvent, command);
    }

    private static void RepeatThenRelease(Key command, ModifierKeys remaining = ModifierKeys.None)
    {
        var repeated = Send(Target, command, remaining, Keyboard.PreviewKeyDownEvent);
        Assert.False(repeated.IsRepeat);
        if (Keyboard.FocusedElement is UIElement target)
            Send(target, command, remaining, Keyboard.PreviewKeyUpEvent);
    }

    private static void Press(Key command, ModifierKeys modifiers = ModifierKeys.None)
    {
        Send(Target, command, modifiers, Keyboard.PreviewKeyDownEvent);
        if (Keyboard.FocusedElement is UIElement target)
            Send(target, command, modifiers, Keyboard.PreviewKeyUpEvent);
    }

    [Fact]
    public Task GalleryOnlyStartsRenamingOnAFreshF2Press() => StaThread.Run(() =>
    {
        var history = new RecentImages();
        history.Configure(true, 5);
        Assert.True(history.Remember(new Whiteboard(48, 40, false).Create()));
        var entry = Assert.Single(history.Entries);
        var gallery = new RecentWindow(history);
        try
        {
            gallery.Show();
            Assert.True(gallery.Activate());
            gallery.List.Focus();
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            ReleaseShift(Key.F2);
            RepeatThenRelease(Key.F2);
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            Assert.Same(entry, gallery.List.SelectedItem);
            Press(Key.F2);
            Assert.True(gallery.EntryName.IsKeyboardFocusWithin);
            Assert.Same(entry, Assert.Single(history.Entries));
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task ReleasingShiftDoesNotRemoveTheSelectedRecentImage() => StaThread.Run(() =>
    {
        var history = new RecentImages();
        history.Configure(true, 5);
        Assert.True(history.Remember(new Whiteboard(48, 40, false).Create()));
        Assert.True(history.Remember(new Whiteboard(36, 28, false).Create()));
        var before = history.Entries.ToArray();
        var revision = history.Revision;
        var gallery = new RecentWindow(history);
        try
        {
            gallery.Show();
            Assert.True(gallery.Activate());
            gallery.List.Focus();
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            Assert.Same(before[0], Assert.Single(gallery.List.SelectedItems.Cast<RecentImage>()));
            ReleaseShift(Key.Delete);
            Assert.Equal(revision, history.Revision);
            RepeatThenRelease(Key.Delete);
            Assert.Equal(2, history.Entries.Count);
            Assert.Equal(revision, history.Revision);
            Assert.Same(before[0], gallery.List.SelectedItem);
            Assert.Same(before[0].Image, gallery.Preview.Source);

            Press(Key.Delete);
            Assert.Same(before[1], Assert.Single(history.Entries));
        }
        finally { gallery.Close(); }
    });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public Task GalleryRemovalButtonRequiresAnUnmodifiedNewPress(Key key) => StaThread.Run(() =>
    {
        var history = new RecentImages();
        history.Configure(true, 5);
        Assert.True(history.Remember(new Whiteboard(48, 40, false).Create()));
        Assert.True(history.Remember(new Whiteboard(36, 28, false).Create()));
        var before = history.Entries.ToArray();
        var gallery = new RecentWindow(history);
        try
        {
            gallery.Show();
            Assert.True(gallery.Activate());
            Assert.True(gallery.Remove.Focus());
            Assert.Same(before[0], gallery.List.SelectedItem);
            Send(gallery.Remove, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            Send(gallery.Remove, key, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            Assert.Equal(2, history.Entries.Count);
            Assert.Same(gallery.Remove, Target);
            Send(gallery.Remove, Key.LeftCtrl, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, key);
            RepeatThenRelease(key);
            Assert.Equal(2, history.Entries.Count);
            Assert.Same(before[0], gallery.List.SelectedItem);
            Assert.Same(gallery.Remove, Target);
            Press(key);
            Assert.Same(before[1], Assert.Single(history.Entries));
        }
        finally { gallery.Close(); }
    });

    [Theory]
    [InlineData(Key.C, false)]
    [InlineData(Key.C, true)]
    [InlineData(Key.T, false)]
    [InlineData(Key.T, true)]
    public Task ReleasingShiftDoesNotAcceptTheEditorImage(Key command, bool inline) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var image = new Whiteboard(340, 210, false).Create();
        var outputs = new List<CaptureAction>();
        var editor = new EditorWindow(image, (action, _, _) => { outputs.Add(action); return Task.FromResult(false); });
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, 340, 210);
        var overlay = inline ? new OverlayWindow(area, image) : null;
        try
        {
            if (overlay == null)
            {
                editor.Show();
                Assert.True(editor.Activate());
            }
            else
            {
                overlay.ShowOnDisplay();
                overlay.ShowActions(area);
                overlay.BeginAnnotation(editor, area, true);
                Assert.True(overlay.Activate());
            }
            editor.FocusDrawing();
            Assert.IsType<AnnotationSurface>(Target);
            ReleaseShift(command, ModifierKeys.Control);
            Assert.Empty(outputs);
            RepeatThenRelease(command, ModifierKeys.Control);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Empty(outputs);
            Assert.False(editor.Accepted);

            editor.FocusDrawing();
            Press(command, ModifierKeys.Control);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(command == Key.C ? CaptureAction.Copy : CaptureAction.Pin, Assert.Single(outputs));
        }
        finally
        {
            editor.Close();
            overlay?.EndAnnotation();
            overlay?.Close();
        }
    });

    [Theory]
    [InlineData(Key.Back)]
    [InlineData(Key.Delete)]
    public Task ReleasingShiftDoesNotDeleteAMaskOnTheCanvas(Key command) => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(340, 210, false).Create(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var cover = layer.Create(MarkTool.Redact, [new(10, 10), new(60, 60)], Brushes.Black, 2, "");
            layer.Add(cover.Tool, cover);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            var point = new Point(32, 24);
            editor.SelectAt(point);
            editor.FocusDrawing();
            Assert.Same(cover, layer.Hit(point));
            ReleaseShift(command);
            Assert.Same(cover, layer.Hit(point));
            RepeatThenRelease(command);
            Assert.Same(cover, layer.Hit(point));
            Assert.True(layer.CanUndo);
            Press(command);
            Assert.Null(layer.Hit(point));
            editor.Undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(cover, layer.Hit(point));
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task ReleasingShiftBeforeSpaceDoesNotStartACanvasLabel() => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(340, 210, false).Create(),
            (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            editor.ToolButton(MarkTool.Text).IsChecked = true;
            editor.FocusDrawing();
            var view = Assert.IsType<AnnotationSurface>(Target);
            ReleaseShift(Key.Space);
            RepeatThenRelease(Key.Space);
            Assert.Same(view, Target);
            Assert.False(editor.Layer.CanUndo);
            Press(Key.Space);
            Assert.IsType<TextBox>(Target);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task ReleasingShiftDoesNotCopyAnOpenPin() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        int copies = 0;
        var pins = new PinWindows
        {
            CopyImage = (_, _) => { copies++; return Task.CompletedTask; },
            Output = (_, _) => throw new InvalidOperationException()
        };
        try
        {
            var pin = pins.Add(new Whiteboard(128, 96, false).Create(), NativeDesktop.CursorPosition());
            Assert.True(pin.Activate());
            pin.Focus();
            Assert.Same(pin, Window.GetWindow(Target));
            ReleaseShift(Key.C, ModifierKeys.Control);
            Assert.Equal(0, copies);
            RepeatThenRelease(Key.C, ModifierKeys.Control);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(0, copies);
            Press(Key.C, ModifierKeys.Control);
            StaThread.Until(() => copies > 0);
            Assert.Equal(1, copies);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task HeldCopyDoesNotTransferFromThePinToolbarToItsCanvas() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        int copies = 0;
        var pins = new PinWindows
        {
            CopyImage = (_, _) => { copies++; return Task.CompletedTask; },
            Output = (_, _) => throw new InvalidOperationException()
        };
        try
        {
            var pin = pins.Add(new Whiteboard(350, 220, false).Create(), NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            Assert.True(editor.Activate());
            Assert.True(editor.CopyCommand.Focus());
            ReleaseShift(Key.C, ModifierKeys.Control);
            WithKeys(ModifierKeys.Control, () =>
            {
                Assert.True(pin.Activate());
                editor.FocusDrawing();
            }, Key.C);
            Assert.IsType<AnnotationSurface>(Target);
            RepeatThenRelease(Key.C, ModifierKeys.Control);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(0, copies);

            Press(Key.C, ModifierKeys.Control);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(1, copies);
            Assert.True(editor.IsVisible);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(Key.C)]
    [InlineData(Key.S)]
    public Task RetryingEditorOutputRequiresReleasingTheCommandKey(Key key) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var outputs = new List<CaptureAction>();
        var editor = new EditorWindow(new Whiteboard(320, 160, false).Create(),
            (action, _, _) => { outputs.Add(action); return Task.FromResult(false); });
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            editor.FocusDrawing();
            const ModifierKeys ctrl = ModifierKeys.Control;
            var expected = key == Key.C ? CaptureAction.Copy : CaptureAction.Save;
            Send(Target, key, ctrl, Keyboard.PreviewKeyDownEvent);
            WithKeys(ctrl, () => StaThread.Until(() => editor.IsEnabled), key);
            Assert.Equal(expected, Assert.Single(outputs));
            editor.FocusDrawing();
            Send(Target, Key.LeftShift, ctrl | ModifierKeys.Shift, Keyboard.PreviewKeyDownEvent, key);
            Send(Target, Key.LeftShift, ctrl, Keyboard.PreviewKeyUpEvent, key);
            RepeatThenRelease(key, ctrl);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(expected, Assert.Single(outputs));
            Press(key, ctrl);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(new[] { expected, expected }, outputs);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task ReleaseDuringDisabledOutputAllowsImmediateRetry() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputs = new List<CaptureAction>();
        var editor = new EditorWindow(new Whiteboard(320, 160, false).Create(),
            (action, _, _) => { outputs.Add(action); return canceled.Task; });
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            editor.FocusDrawing();
            Send(Target, Key.S, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            StaThread.Until(() => outputs.Count > 0);
            Assert.False(editor.IsEnabled);
            Assert.Equal(CaptureAction.Save, Assert.Single(outputs));
            // The disabled window receives no key-up when both keys are released.
            WithKeys(ModifierKeys.None, () =>
            {
                canceled.SetResult(false);
                StaThread.Until(() => editor.IsEnabled);
            });
            editor.FocusDrawing();
            Send(Target, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            Press(Key.S, ModifierKeys.Control);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(new[] { CaptureAction.Save, CaptureAction.Save }, outputs);
        }
        finally { canceled.TrySetResult(false); editor.Close(); }
    });

    [Fact]
    public Task ReleasingControlDoesNotChooseTheSelectedEditorMenuAction() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var outputs = new List<CaptureAction>();
        var editor = new EditorWindow(new Whiteboard(320, 160, false).Create(),
            (action, _, _) => { outputs.Add(action); return Task.FromResult(false); }) { Width = 900 };
        void Pump() => editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            editor.UpdateLayout();
            editor.FitToolbar(900);
            var launcher = editor.Commands.Children.OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "AnnotationGroup-file");
            launcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var menu = editor.AnnotationMenu;
            Assert.True(menu.IsOpen);
            var item = menu.Items.OfType<MenuItem>()
                .Single(i => AutomationProperties.GetAutomationId(i) == "AnnotationAction-quick-saveMenuItem");
            Assert.True(item.Focus());
            Send(item, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            Assert.True(Send(item, Key.Enter, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent).Handled);
            Send(item, Key.LeftCtrl, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, Key.Enter);
            Assert.False(Send(item, Key.Enter, ModifierKeys.None, Keyboard.PreviewKeyDownEvent).IsRepeat);
            WithKeys(ModifierKeys.None, Pump, Key.Enter);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Empty(outputs);
            Assert.True(menu.IsOpen);
            Send(item, Key.Enter, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
            Send(item, Key.Enter, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
            Pump();
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(CaptureAction.QuickSave, Assert.Single(outputs));
        }
        finally { editor.AnnotationMenu.IsOpen = false; editor.Close(); }
    });
}
