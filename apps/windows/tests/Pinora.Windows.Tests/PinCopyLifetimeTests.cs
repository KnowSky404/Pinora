using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinCopyLifetimeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("GifCopyOriginal")]
    [InlineData("PinCopySourceText")]
    public Task BusyPinReportsIgnoredCopyWithoutQueueingAnOutput(string? command) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0, saves = 0;
        byte[]? gif = null;
        string? text = null;
        var pins = new PinWindows
        {
            CopyImage = (_, _) => ++writes == 1 ? pending.Task : Task.CompletedTask,
            CopyGif = (_, bytes, _) => { gif = bytes; return Task.CompletedTask; },
            CopyText = value => text = value,
            Output = (_, _) => saves++
        };
        try
        {
            var frame = new Whiteboard(320, 180, false).Create();
            var step = new GifStep(new(0, 0, 320, 180), 60000, 0, false);
            Animation? animation = command == "GifCopyOriginal"
                ? new([frame, frame], new(320, 180, null, [step, step], 0, 4, false), [1, 2, 3, 4]) : null;
            var pin = pins.Add(frame, NativeDesktop.CursorPosition(), animation, command == "PinCopySourceText" ? "test" : null);
            var items = pin.ContextMenu!.Items.OfType<MenuItem>();
            var copy = items.Single(i => Equals(i.Header, Ui.CopyDisplayedPixelsCtrlC));
            var second = command == null ? copy : items.SelectMany(i => i.Items.OfType<MenuItem>())
                .Single(i => AutomationProperties.GetAutomationId(i) == command);
            static void Activate(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Activate(copy);
            Activate(second);
            Assert.Equal(1, writes);
            var body = Assert.Single(((Grid)pin.Content).Children.OfType<Grid>());
            var hint = Assert.Single(body.Children.OfType<TextBlock>());
            Assert.Equal(Visibility.Visible, hint.Visibility);
            Assert.Equal(Ui.Chinese ? "正在处理贴图，请稍后重试。" : "Pin is busy. Try again shortly.", hint.Text);
            pin.Send(CaptureAction.Save);
            pending.SetResult();
            StaThread.Until(() => pin.Title != Ui.PinoraWorkingDialog);
            Assert.Equal((1, 0), (writes, saves));
            Assert.Null(gif);
            Assert.Null(text);
            Activate(second);
            pin.Send(CaptureAction.Save);
            Assert.Equal(command == null ? 2 : 1, writes);
            Assert.Same(animation?.Original, gif);
            Assert.Equal(command == "PinCopySourceText" ? "test" : null, text);
            Assert.Equal(1, saves);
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
    public Task FailedPinCopyRestoresTheTitleAndClosingCancelsTheRetry() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new List<CancellationToken>();
        var pins = new PinWindows
        {
            CopyImage = (_, token) =>
            {
                attempts.Add(token);
                return attempts.Count == 1 ? Task.FromException(new ExternalException()) : retry.Task;
            }
        };
        try
        {
            var pin = pins.Add(new Whiteboard(128, 96, false).Create(), NativeDesktop.CursorPosition());
            var copy = pin.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, Ui.CopyDisplayedPixelsCtrlC));
            string title = pin.Title;
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Single(attempts);
            var body = Assert.Single(((Grid)pin.Content).Children.OfType<Grid>());
            Assert.Equal(Ui.PinoraOperationFailedRetry, Assert.Single(body.Children.OfType<TextBlock>()).Text);
            Assert.Equal(title, pin.Title);
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(2, attempts.Count);
            Assert.Equal(Ui.PinoraWorkingDialog, pin.Title);
            pin.Close();
            Assert.True(attempts[1].IsCancellationRequested);
            retry.SetResult();
            pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(Ui.PinoraWorkingDialog, pin.Title);
        }
        finally
        {
            retry.TrySetResult();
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
