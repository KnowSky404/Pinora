using System.Diagnostics;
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

    private static void Request(Window owner, Button output, bool? apply)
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
                Click(apply == true ? dialog.Apply : dialog.Back);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        Click(output);
        Wait(response.Task);
        Assert.Equal(apply.HasValue, shown);
    }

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
