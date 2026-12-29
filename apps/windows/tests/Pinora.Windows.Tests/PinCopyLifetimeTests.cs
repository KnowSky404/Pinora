using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinCopyLifetimeTests
{
    [Fact]
    public Task BusyPinReportsIgnoredCopyWithoutQueueingAnOutput() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0, saves = 0;
        var pins = new PinWindows
        {
            CopyImage = (_, _) => ++writes == 1 ? pending.Task : Task.CompletedTask,
            Output = (_, _) => saves++
        };
        try
        {
            var pin = pins.Add(new Whiteboard(320, 180, false).Create(), NativeDesktop.CursorPosition());
            var copy = pin.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, Ui.CopyDisplayedPixelsCtrlC));
            void Copy() => copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Copy();
            Copy();
            Assert.Equal(1, writes);
            var body = Assert.Single(((Grid)pin.Content).Children.OfType<Grid>());
            var hint = Assert.Single(body.Children.OfType<TextBlock>());
            Assert.Equal(Visibility.Visible, hint.Visibility);
            Assert.Equal(Ui.Chinese ? "正在处理贴图，请稍后重试。" : "Pin is busy. Try again shortly.", hint.Text);
            pin.Send(CaptureAction.Save);
            pending.SetResult();
            StaThread.Until(() => pin.Title != Ui.PinoraWorkingDialog);
            Assert.Equal((1, 0), (writes, saves));
            Copy();
            pin.Send(CaptureAction.Save);
            Assert.Equal((2, 1), (writes, saves));
            pin.Close();
            pin.Send(CaptureAction.Save);
            Assert.Equal(1, saves);
        }
        finally
        {
            pending.TrySetResult();
            pins.CloseAll();
        }
    });

    [Fact]
    public Task FailedCopyCanBeRetriedAndClosingCancelsThePendingWrite() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var outputs = new List<CaptureAction>();
        var attempts = new List<CancellationToken>();
        var pins = new PinWindows
        {
            Output = (action, _) => outputs.Add(action),
            CopyImage = (_, token) =>
            {
                attempts.Add(token);
                return attempts.Count == 1
                    ? Task.FromException(new ExternalException("Clipboard busy"))
                    : Task.Delay(Timeout.Infinite, token);
            }
        };

        try
        {
            var pin = pins.Add(new Whiteboard(320, 180, false).Create(), NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));

            Click(editor.CopyCommand);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Empty(outputs);
            Assert.Single(attempts);
            Assert.True(editor.IsVisible);

            Click(editor.SaveCommand);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(CaptureAction.Save, Assert.Single(outputs));
            Assert.Single(attempts);

            Click(editor.CopyCommand);
            StaThread.Until(() => attempts.Count == 2);
            var pending = attempts[1];
            Assert.False(pending.IsCancellationRequested);
            Assert.False(editor.IsEnabled);
            editor.Close();
            Assert.True(pending.IsCancellationRequested);
            StaThread.Until(() => editor.IsEnabled);
            Assert.Equal(CaptureAction.Save, Assert.Single(outputs));
            Assert.Equal(2, attempts.Count);
        }
        finally { pins.CloseAll(); }
    });

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
