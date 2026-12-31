using System.Diagnostics;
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
public sealed class SelectionEscapeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CopyAfterLeavingAFieldUsesTheMarkedImageRatherThanTheDesktop(bool ink) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, 760, 420);
        var pixels = new byte[CapturedFrame.ByteCount(area)];
        Array.Fill(pixels, (byte)255);
        var frame = new CapturedFrame(area, pixels);
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)],
            cursorPosition: () => new(work.X + 30, work.Y + 30), preferences: new() { SmartWindowSelection = false });
        EditorWindow? editor = null;
        var copied = new List<BitmapSource>();
        session.CreateEditor = (_, image) => editor = new EditorWindow(image, (action, result, _) =>
            session.WithoutOverlays(() =>
            {
                Assert.Equal(CaptureAction.Copy, action);
                copied.Add(result);
                return Task.FromResult(true);
            }), commandKeys: session.CommandKeys);

        var selected = session.Interact(Stopwatch.GetTimestamp());
        Assert.True(session.Resize(area));
        var overlay = Assert.Single(PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher).Select(s => s.RootVisual).OfType<OverlayWindow>());
        Assert.True(overlay.Activate());
        void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(overlay)!, 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            CommandKeyInput.WithKeys(modifiers, () => overlay.RaiseEvent(e));
            Assert.True(e.Handled);
        }
        Press(Key.E);
        StaThread.Until(() => editor != null);
        var layer = editor!.Layer;
        var cover = layer.Create(MarkTool.Redact, [new(10, 10), new(60, 60)], Brushes.Black, 2, "");
        layer.Add(cover.Tool, cover);
        if (ink)
        {
            editor.UseCustomColor.IsChecked = true;
            editor.Workspace.UpdateLayout();
            editor.CustomColor.FocusInput();
            Assert.True(editor.CustomColor.IsKeyboardFocusWithin);
        }
        else
        {
            editor.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.ExportOptions.UpdateLayout();
            Assert.True(editor.Radius.Focus());
        }

        var field = Assert.IsType<TextBox>(Keyboard.FocusedElement);
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(field)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        field.RaiseEvent(escape);
        Assert.True(escape.Handled);
        Assert.Empty(copied);
        Assert.False(selected.IsCompleted);
        Press(Key.C, ModifierKeys.Control);
        StaThread.Until(() => selected.IsCompleted);
        // The capture controller uses the frozen frame when a plain whole-display
        // selection returns. Follow that path too, without writing to the clipboard.
        if (selected.GetAwaiter().GetResult() is { } choice)
        {
            Assert.Equal(CaptureAction.Copy, choice.Action);
            Assert.True(choice.FromDesktop);
            copied.Add(Assert.IsAssignableFrom<BitmapSource>(session.WholeDisplay(choice.Bounds)));
        }
        var output = Assert.Single(copied);
        var pixel = new byte[4];
        output.CopyPixels(new Int32Rect(30, 30, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
        Assert.Equal(area, session.EditedBounds);
    });
}
