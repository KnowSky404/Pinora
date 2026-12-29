using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class GifFrameTests
{
    private static Animation Sample()
    {
        var step = new GifStep(new(0, 0, 128, 96), 60000, 0, false);
        var plan = new GifPlan(128, 96, null, [step, step], 0, 4, false);
        return new([new Whiteboard(128, 96, false).Create(), new Whiteboard(128, 96, true).Create()],
            plan, [1, 2, 3, 4]);
    }

    private static MenuItem Gif(PinWindow pin) =>
        pin.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "GIF"));

    private static MenuItem Command(PinWindow pin, string id) =>
        Gif(pin).Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    [Fact]
    public Task OpenMenuHoldsAnAutoplayingFrameUntilTheMenuCloses() => StaThread.Run(() =>
    {
        static void RunDispatcherFor(TimeSpan delay)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = delay };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        var animation = Sample();
        var step = animation.Plan.Frames[0] with { Delay = 120 };
        animation = animation with { Plan = animation.Plan with { Frames = [step, step], Repeat = 0 } };
        BitmapSource? displayed = null;
        var pins = new PinWindows { Output = (_, image) => displayed = image };
        try
        {
            var pin = pins.Add(animation.Frames[0], NativeDesktop.CursorPosition(), animation);
            var menu = pin.ContextMenu!;
            menu.PlacementTarget = pin;
            menu.IsOpen = true;
            RunDispatcherFor(TimeSpan.FromMilliseconds(400));
            Assert.Contains("1/2", Gif(pin).InputGestureText);
            pin.Send(CaptureAction.Save);
            Assert.Same(animation.Frames[0], displayed);
            Click(Command(pin, "GifNewPin"));
            menu.IsOpen = false;
            RunDispatcherFor(TimeSpan.FromMilliseconds(400));
            pin.Send(CaptureAction.Save);
            Assert.Same(animation.Frames[1], displayed);
            var still = Assert.Single(pins.HideForCapture().OfType<PinWindow>(), item => item != pin);
            Assert.Same(animation.Frames[0], still.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BusyAndObsoleteCommandsCannotCreateOrReplaceAPin(bool close) => StaThread.Run(() =>
    {
        var copy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pins = new PinWindows { CopyImage = (_, _) => copy.Task };
        var animation = Sample();
        try
        {
            var pin = pins.Add(animation.Frames[0], NativeDesktop.CursorPosition(), animation);
            var create = Command(pin, "GifNewPin");
            var next = Command(pin, "GifNext");
            var confirm = Assert.Single(Command(pin, "GifReplace").Items.OfType<MenuItem>());
            Assert.Equal("GifConfirm", AutomationProperties.GetAutomationId(confirm));
            Assert.Contains(Ui.Chinese ? "无法恢复" : "permanently", (string)confirm.Header);
            void ObsoleteClicks() { Click(next); Click(create); Click(confirm); }
            if (close)
            {
                var command = pin.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Ui.CopyDisplayedPixelsCtrlC));
                pin.Dispatcher.InvokeAsync(() => Click(command));
                pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                ObsoleteClicks();
                Assert.Same(animation, pin.Snapshot().Animation);
                Assert.Single(pins.Entries());
                pin.Close();
                copy.SetResult();
                pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            else Click(confirm);
            ObsoleteClicks();
            Assert.Equal(close ? 0 : 1, pins.Entries().Length);
            Assert.Same(animation.Frames[0], pin.Snapshot().Image);
            Assert.Same(close ? animation : null, pin.Snapshot().Animation);
        }
        finally
        {
            copy.TrySetResult();
            pins.CloseAll();
        }
    });

    [Fact]
    public Task MenuIdentifiesTheSteppedFrameWithoutCopyingOriginalMetadata() => StaThread.Run(() =>
    {
        BitmapSource? copied = null;
        var pins = new PinWindows { CopyImage = (bitmap, _) => { copied = bitmap; return Task.CompletedTask; } };
        var animation = Sample();
        try
        {
            var pin = pins.Add(animation.Frames[0], NativeDesktop.CursorPosition(), animation);
            pin.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(pin)!, 0, Key.D2)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            var menu = pin.ContextMenu!;
            menu.PlacementTarget = pin;
            menu.IsOpen = true;
            pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var gif = Gif(pin);
            Assert.Contains("2/2", gif.InputGestureText);
            Assert.Same(Command(pin, "GifNewPin"), gif.Items.OfType<MenuItem>().First());
            Assert.Equal(Ui.CopyOriginalGIFIncludesMetadata, Command(pin, "GifCopyOriginal").Header);
            menu.IsOpen = false;
            pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Click(menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Ui.CopyDisplayedPixelsCtrlC)));
            Assert.Same(animation.Frames[1], copied);
            Click(Command(pin, "GifPrevious"));
            menu.IsOpen = true;
            pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Contains("1/2", Gif(pin).InputGestureText);
            menu.IsOpen = false;
            Assert.Same(animation, pin.Snapshot().Animation);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task NewPinKeepsItsFrameAcrossPlaybackChangesAndReopen() => StaThread.Run(() =>
    {
        var pins = new PinWindows { Remember = true };
        var animation = Sample();
        try
        {
            pins.Isolate(2);
            var pin = pins.Add(animation.Frames[0], NativeDesktop.CursorPosition(), animation);
            Assert.False(pin.ImageDoubleClick(ModifierKeys.Shift));
            Click(Command(pin, "GifNext"));
            Assert.False(pin.ImageDoubleClick(ModifierKeys.Shift));
            long before = pins.Available;
            Click(Command(pin, "GifNewPin"));
            Assert.Equal(before - 128 * 96, pins.Available);
            Assert.Same(animation, pin.Snapshot().Animation);
            Click(Command(pin, "GifPrevious"));
            var visible = pins.HideForCapture();
            pins.RestoreAfterCapture(visible);
            var copy = Assert.Single(visible.OfType<PinWindow>(), window => window != pin);
            Assert.Equal(pins.CurrentGroup, copy.Group);
            Assert.Null(copy.Snapshot().Animation);
            Assert.Same(animation.Frames[1], copy.Snapshot().Image);
            Assert.True(copy.Snapshot().Image.IsFrozen);
            Assert.True(copy.ImageDoubleClick(ModifierKeys.Shift));
            copy.Close();
            Assert.Equal(before, pins.Available);
            pins.Reopen();
            var restored = Assert.Single(pins.HideForCapture().OfType<PinWindow>(), window => window != pin);
            Assert.Same(animation.Frames[1], restored.Snapshot().Image);
            Assert.Null(restored.Snapshot().Animation);
            Assert.Same(animation, pin.Snapshot().Animation);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FullWindowOrPixelBudgetCannotReplaceTheAnimation(bool windowLimit) => StaThread.Run(() =>
    {
        var pins = new PinWindows();
        var animation = Sample();
        var point = NativeDesktop.CursorPosition();
        try
        {
            if (!windowLimit)
            {
                // Share a frozen frame to exercise the accounting limit without allocating 24M pixels.
                var frame = new Whiteboard(500, 400, false).Create();
                var step = new GifStep(new(0, 0, 500, 400), 60000, 0, false);
                animation = new Animation(Enumerable.Repeat(frame, 120).ToArray(),
                    new GifPlan(500, 400, null, Enumerable.Repeat(step, 120).ToArray(), 0, 0, false), []);
            }
            var pin = pins.Add(animation.Frames[0], point, animation);
            if (windowLimit)
                for (int i = 1; i < 12; i++) pins.Add(animation.Frames[0], point);
            Assert.Equal(0, pins.Available);
            var ids = pins.Entries().Select(entry => entry.Id).ToArray();
            Click(Command(pin, "GifNewPin"));
            Assert.Equal(ids, pins.Entries().Select(entry => entry.Id));
            Assert.Same(animation, pin.Snapshot().Animation);
            Assert.Equal(0, pins.Available);
        }
        finally { pins.CloseAll(); }
    });
}
