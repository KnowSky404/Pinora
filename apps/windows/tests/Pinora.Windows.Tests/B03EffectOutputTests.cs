using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class B03EffectOutputTests
{
    private static BitmapSource Image()
    {
        var pixels = new byte[48 * 48 * 4];
        new Random(17).NextBytes(pixels);
        var source = BitmapSource.Create(48, 48, 96, 96, PixelFormats.Bgr32, null, pixels, 48 * 4);
        source.Freeze();
        return source;
    }

    private static byte[] Pixels(BitmapSource image)
    {
        var pixels = new byte[48 * 48 * 4];
        image.CopyPixels(pixels, 48 * 4, 0);
        return pixels;
    }

    private static void Until(Func<bool> complete)
    {
        var timer = Stopwatch.StartNew();
        while (!complete() && timer.Elapsed < TimeSpan.FromSeconds(8))
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(complete());
    }

    private static void Wait(Task task)
    {
        Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Request(Window owner, Button output, bool? apply) =>
        Assert.Equal(apply.HasValue, Respond(owner, output, apply == true));

    private static bool Respond(Window owner, Button output, bool apply)
    {
        // Exercise the actual modal prompt, including its reparented inline owner.
        bool shown = false;
        var response = owner.Dispatcher.InvokeAsync(() =>
        {
            var dialog = owner.OwnedWindows.OfType<EditorWindow.EffectConfirmation>().SingleOrDefault();
            if (dialog == null) return;
            shown = true;
            try
            {
                Assert.Equal(Ui.Chinese ? "应用并继续" : "Apply and continue", dialog.Apply.Content);
                Assert.Equal(Ui.Chinese ? "返回编辑" : "Return to editing", dialog.Back.Content);
                Click(apply ? dialog.Apply : dialog.Back);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        Click(output);
        Wait(response.Task);
        return shown;
    }

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    private static bool Shortcut(UIElement control, Key key)
    {
        Assert.Same(control, Keyboard.FocusedElement);
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(control)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        // Change only this STA thread's modifier state for one routed event.
        var original = new byte[256];
        Assert.True(GetKeyboardState(original));
        var keys = new byte[256];
        keys[0x11] = keys[0xa2] = 0x80;
        if (key == Key.Z) keys[0x10] = keys[0xa0] = 0x80;
        try
        {
            Assert.True(SetKeyboardState(keys));
            Assert.Equal(key == Key.Z ? ModifierKeys.Control | ModifierKeys.Shift : ModifierKeys.Control, Keyboard.Modifiers);
            control.RaiseEvent(args);
        }
        finally { Assert.True(SetKeyboardState(original)); }
        return args.Handled;
    }

    [Theory]
    [InlineData(Key.Y, false, false)]
    [InlineData(Key.Z, true, false)]
    [InlineData(Key.Y, true, true)]
    [InlineData(Key.Z, false, true)]
    public Task RedoNeverSkipsConfirmationOrCopiesThePreviousMask(Key key, bool ellipse, bool hasRedo) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var outputs = new List<byte[]>();
        var editor = new EditorWindow(Image(), (_, image, _) =>
        {
            outputs.Add(Pixels(image));
            return Task.FromResult(false);
        });
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            Wait(layer.ApplyEffect(MarkTool.Mosaic, new Rect(4, 4, 36, 36), 2, false, default));
            if (hasRedo)
            {
                var extra = layer.Create(MarkTool.Rectangle, [new(1, 1), new(46, 46)], Brushes.Black, 2, "");
                layer.Add(extra.Tool, extra);
                Click(editor.Undo);
            }
            var mask = layer.Hit(new(20, 20))!;
            var old = layer.FlattenAsync(default);
            Wait(old);
            var expected = layer.DraftCopy();
            int size = ellipse ? 2 : 12;
            Wait(expected.EditEffect(mask, size, ellipse, default));
            var applied = expected.FlattenAsync(default);
            Wait(applied);
            Assert.NotEqual(Pixels(old.Result), Pixels(applied.Result));
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(20, 20));
            editor.UpdateLayout();
            Control input = ellipse ? editor.EditEllipse : editor.EditEffectSize;
            Assert.True(input.Focus());
            void Edit(bool changed)
            {
                if (ellipse) editor.EditEllipse.IsChecked = changed;
                else editor.EditEffectSize.Value = changed ? size : 2;
                Assert.Equal(hasRedo && !changed, editor.Redo.IsEnabled);
            }
            Edit(true);
            Edit(false);
            Edit(true);

            Assert.True(Shortcut(input, key));
            Click(editor.Redo);
            Assert.Empty(outputs);
            bool stillFocused = input.IsKeyboardFocused;
            bool asked = Respond(editor, editor.CopyCommand, false);
            Until(() => editor.IsEnabled);
            bool sentPrevious = outputs.Any(image => image.SequenceEqual(Pixels(old.Result)));
            Assert.False(sentPrevious, "Copy returned the previous mosaic without confirming the pending edit.");
            Assert.True(asked);
            Assert.Empty(outputs);
            Assert.True(stillFocused);
            Assert.False(editor.Redo.IsEnabled);
            Assert.Equal(hasRedo, layer.CanRedo);
            Assert.Same(mask, layer.Hit(new(20, 20)));
            Assert.Equal(size, editor.EditEffectSize.Value);
            Assert.Equal(ellipse, editor.EditEllipse.IsChecked);
            Request(editor, editor.CopyCommand, true);
            Until(() => editor.IsEnabled && outputs.Count != 0);
            Assert.Equal(Pixels(applied.Result), Assert.Single(outputs));
            Assert.False(layer.CanRedo);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(Key.Y)]
    [InlineData(Key.Z)]
    public Task UnavailableRedoKeepsCleanSelectionAndUndoDiscardsOnlyTheDraft(Key key) => StaThread.Run(() =>
    {
        var editor = new EditorWindow(Image(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var rect = layer.Create(MarkTool.Rectangle, [new(2, 2), new(38, 38)], Brushes.Black, 2, "");
            layer.Add(rect.Tool, rect);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(20, 2));
            editor.UpdateLayout();
            Assert.True(editor.EditWidth.Focus());
            Assert.False(editor.Redo.IsEnabled);
            Assert.True(Shortcut(editor.EditWidth, key));
            Assert.Same(editor.EditWidth, Keyboard.FocusedElement);
            Assert.True(editor.SelectionBar.IsVisible);
            editor.EditWidth.Value = 8;
            Click(editor.Undo);
            Assert.Same(rect, layer.Hit(new(20, 2)));
            Assert.False(editor.SelectionBar.IsVisible);
            Click(editor.Undo);
            Assert.True(editor.Redo.IsEnabled);
            Assert.Null(layer.Hit(new(20, 2)));
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(Key.Y, true)]
    [InlineData(Key.Z, false)]
    public Task RedoPreservesPendingTextAndInvalidInputUntilCancelled(Key key, bool invalid) => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(640, 320, false).Create(), (_, _, _) => throw new InvalidOperationException());
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var label = layer.Create(MarkTool.Text, [new(20, 40)], Brushes.Black, 3, "before");
            layer.Add(label.Tool, label);
            var extra = layer.Create(MarkTool.Rectangle, [new(200, 40), new(240, 90)], Brushes.Black, 2, "");
            layer.Add(extra.Tool, extra);
            Click(editor.Undo);
            Assert.True(editor.Redo.IsEnabled);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(label.Bounds.Left + 2, label.Bounds.Top + 2));
            editor.UpdateLayout();
            Assert.True(editor.EditText.Focus());
            if (!invalid) editor.EditText.Text = "after";
            Assert.False(Shortcut(editor.EditText, key));
            if (invalid) editor.EditColor.Text = "#XYZXYZ";
            Assert.True(editor.EditFontPixels.Focus());
            Assert.False(editor.EditFontPixels.IsDropDownOpen);
            Assert.True(Shortcut(editor.EditFontPixels, key));
            Assert.Equal(invalid ? "before" : "after", editor.EditText.Text);
            if (invalid) Assert.Equal("#XYZXYZ", editor.EditColor.Text);
            Assert.Same(editor.EditFontPixels, Keyboard.FocusedElement);
            Assert.Equal(!invalid, editor.ApplyEdit.IsEnabled);
            Assert.False(editor.Redo.IsEnabled);
            Assert.True(layer.CanRedo);
            Click(editor.CancelEdit);
            Assert.True(editor.Redo.IsEnabled);
            editor.FocusDrawing();
            Assert.True(Shortcut(Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement), key));
            Assert.Same(extra, layer.Hit(new(220, 40)));
            Assert.False(editor.Redo.IsEnabled);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(Key.S)]
    [InlineData(Key.C)]
    public Task DeclinedOutputWithACleanSelectionLeavesRedoUsable(Key key) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new List<CaptureAction>();
        var editor = new EditorWindow(Image(), (action, _, _) => { attempts.Add(action); return pending.Task; });
        try
        {
            editor.Show();
            Assert.True(editor.Activate());
            var layer = editor.Layer;
            var rect = layer.Create(MarkTool.Rectangle, [new(2, 2), new(38, 38)], Brushes.Black, 2, "");
            layer.Add(rect.Tool, rect);
            var extra = layer.Create(MarkTool.Line, [new(10, 20), new(30, 20)], Brushes.Black, 2, "");
            layer.Add(extra.Tool, extra);
            Click(editor.Undo);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(20, 2));
            editor.UpdateLayout();
            Assert.True(editor.EditWidth.Focus());
            Assert.True(editor.Redo.IsEnabled);
            Assert.True(Shortcut(editor.EditWidth, key));
            Until(() => attempts.Count != 0);
            Assert.False(editor.IsEnabled);
            Assert.Equal(key == Key.S ? CaptureAction.Save : CaptureAction.Copy, Assert.Single(attempts));
            pending.SetResult(false);
            Until(() => editor.IsEnabled);
            Assert.True(editor.Redo.IsEnabled);
            Click(editor.Redo);
            Assert.Same(extra, layer.Hit(new(20, 20)));
            Assert.False(editor.Redo.IsEnabled);
        }
        finally
        {
            pending.TrySetResult(false);
            editor.Close();
        }
    });

    [Theory]
    [InlineData("Mosaic", "Copy", "inline")]
    [InlineData("Blur", "Save", "whiteboard")]
    [InlineData("Mosaic", "QuickSave", "pin")]
    [InlineData("Blur", "Pin", "pin")]
    [InlineData("Blur", "Upload", "inline")]
    [InlineData("Magnify", "Scan", "whiteboard")]
    [InlineData("Mosaic", "Ocr", "whiteboard")]
    public Task OutputMatchesExplicitApplication(string tool, string action, string host) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var source = Image();
        var outputs = new List<(CaptureAction Action, BitmapSource Image)>();
        var editor = new EditorWindow(source, (kind, bitmap, _) =>
        {
            outputs.Add((kind, bitmap));
            return Task.FromResult(false);
        });
        var owner = host == "whiteboard" ? editor : new Window { Content = editor.InlineTools(host == "pin") };
        try
        {
            owner.Show();
            var command = Enum.Parse<CaptureAction>(action) switch
            {
                CaptureAction.Copy => editor.CopyCommand,
                CaptureAction.Save => editor.SaveCommand,
                CaptureAction.QuickSave => editor.QuickSaveCommand,
                CaptureAction.Pin => editor.PinCommand,
                CaptureAction.Upload => editor.UploadCommand,
                CaptureAction.Scan => editor.ScanCommand,
                _ => editor.ReadCommand
            };
            Wait(editor.Layer.ApplyEffect(Enum.Parse<MarkTool>(tool), new Rect(4, 4, 36, 36), 2, false, default));
            var before = editor.Layer.Hit(new(20, 20))!;
            var expected = editor.Layer.DraftCopy();
            int size = action == "Scan" ? 2 : 6;
            bool ellipse = action is "Scan" or "Pin" or "Ocr";
            Wait(expected.EditEffect(before, size, ellipse, default));
            var pixels = expected.FlattenAsync(default);
            Wait(pixels);
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(20, 20));
            editor.EditEffectSize.Value = size;
            editor.EditEllipse.IsChecked = ellipse;
            Request(owner, command, false);
            Assert.Empty(outputs);
            Assert.Same(before, editor.Layer.Hit(new(20, 20)));
            Assert.Equal(size, editor.EditEffectSize.Value);
            Assert.Equal(ellipse, editor.EditEllipse.IsChecked);
            Request(owner, command, true);
            Until(() => outputs.Count > 0 && editor.IsEnabled);
            var sent = Assert.Single(outputs);
            Assert.Equal(action, sent.Action.ToString());
            Assert.Equal(Pixels(pixels.Result), Pixels(sent.Image));
            Request(owner, command, null);
            Until(() => outputs.Count == 2 && editor.IsEnabled);
            editor.Layer.Undo();
            Assert.Same(before, editor.Layer.Hit(new(20, 20)));
        }
        finally
        {
            editor.Close();
            if (owner != editor) owner.Close();
        }
    });

    [Fact]
    public Task CyclingLabelsRequiresResolvingAnEffectDraftFirst() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var editor = new EditorWindow(new Whiteboard(320, 240, false).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            var layer = editor.Layer;
            var text = layer.Create(MarkTool.Text, [new(128, 90)], Brushes.Black, 3, "Label");
            layer.Add(text.Tool, text);
            Wait(layer.ApplyEffect(MarkTool.Mosaic, new Rect(8, 8, 36, 36), 4, false, default));
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(16, 16));
            var patch = Assert.IsType<AnnotationLayer.Mark>(view.Selected);
            editor.EditEffectSize.Value = 8;
            editor.FocusDrawing();
            void Cycle() => view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(view)!, 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Cycle();
            Assert.Same(patch, view.Selected);
            Assert.Equal(8, editor.EditEffectSize.Value);
            Click(editor.CancelEdit);
            Cycle();
            Assert.Same(text, view.Selected);
            Assert.Same(patch, layer.Hit(new(16, 16)));
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CancelOrOverlappingEffectKeepsTheEditAndBlocksOutput(bool cancel) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        int outputs = 0;
        var editor = new EditorWindow(Image(), (_, _, _) => { outputs++; return Task.FromResult(false); });
        try
        {
            editor.Show();
            var view = Assert.IsType<AnnotationSurface>(editor.Stage.Child);
            Wait(editor.Layer.ApplyEffect(MarkTool.Blur, new Rect(4, 4, 30, 30), 2, false, default));
            if (!cancel) Wait(editor.Layer.ApplyEffect(MarkTool.Mosaic, new Rect(24, 24, 20, 20), 4, false, default));
            var patch = editor.Layer.Hit(new(12, 12));
            editor.ToolButton(MarkTool.Select).IsChecked = true;
            editor.SelectAt(new(12, 12));
            editor.EditEffectSize.Value = 7;
            editor.ToolButton(MarkTool.Arrow).IsChecked = true;
            Assert.Same(patch, view.Selected);
            if (cancel)
                editor.Workspace.IsEnabledChanged += (_, _) =>
                {
                    if (editor.Workspace.IsEnabled) return;
                    Click(editor.SaveCommand);
                    editor.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor)!, 0,
                        Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                };
            Request(editor, editor.CopyCommand, true);
            Until(() => editor.IsEnabled && editor.Workspace.IsEnabled);
            Assert.Equal(0, outputs);
            Assert.Same(patch, view.Selected);
            Assert.Same(patch, editor.Layer.Hit(new(12, 12)));
            Assert.Equal(7, editor.EditEffectSize.Value);
            Assert.Equal(cancel ? Ui.EffectCancelled : Ui.RemoveTheOverlappingPixelEffectFirst, editor.Status.Text);
        }
        finally { editor.Close(); }
    });
}
