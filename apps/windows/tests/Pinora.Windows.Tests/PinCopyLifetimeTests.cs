using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinCopyLifetimeTests
{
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
            Until(() => editor.IsEnabled);
            Assert.Empty(outputs);
            Assert.Single(attempts);
            Assert.True(editor.IsVisible);

            Click(editor.SaveCommand);
            Until(() => editor.IsEnabled);
            Assert.Equal(CaptureAction.Save, Assert.Single(outputs));
            Assert.Single(attempts);

            Click(editor.CopyCommand);
            Until(() => attempts.Count == 2);
            var pending = attempts[1];
            Assert.False(pending.IsCancellationRequested);
            Assert.False(editor.IsEnabled);
            editor.Close();
            Assert.True(pending.IsCancellationRequested);
            Until(() => editor.IsEnabled);
            Assert.Equal(CaptureAction.Save, Assert.Single(outputs));
            Assert.Equal(2, attempts.Count);
        }
        finally { pins.CloseAll(); }
    });

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Until(Func<bool> complete)
    {
        var timer = Stopwatch.StartNew();
        while (!complete() && timer.Elapsed < TimeSpan.FromSeconds(8))
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(complete());
    }
}
