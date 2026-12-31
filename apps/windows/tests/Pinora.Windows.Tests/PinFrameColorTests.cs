using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using static Pinora.Windows.Tests.CommandKeyInput;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinFrameColorTests
{
    private static void PlaceUnderCursor(PinWindow pin)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var handle = new WindowInteropHelper(pin).Handle;
        var bounds = PinDesktop.Bounds(handle)!.Value;
        var point = NativeDesktop.CursorPosition();
        NativeDesktop.PlaceWindow(handle, bounds with { X = point.X - bounds.Width / 2, Y = point.Y - bounds.Height / 2 });
        Assert.True(pin.Activate());
        pin.Focus();
        pin.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(pin.IsKeyboardFocusWithin);
    }

    private static bool Press(PinWindow pin, Key key)
    {
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(pin)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        pin.RaiseEvent(input);
        return input.Handled;
    }

    [Fact]
    public Task StationaryPointerCopiesTheSteppedFrameInTheSelectedFormat() => StaThread.Run(() =>
    {
        var white = new Whiteboard(128, 96, false).Create();
        var blue = BitmapSource.Create(128, 96, 96, 96, PixelFormats.Bgra32, null,
            Enumerable.Repeat(0xFF00AAFFu, 128 * 96).ToArray(), 128 * 4);
        blue.Freeze();
        var step = new GifStep(new(0, 0, 128, 96), 60000, 0, false);
        var animation = new Animation([white, blue], new(128, 96, null, [step, step], 0, 4, false), [1, 2, 3, 4]);
        var writes = new List<string>();
        var pins = new PinWindows { CopyText = writes.Add };
        try
        {
            var pin = pins.Add(white, NativeDesktop.CursorPosition(), animation);
            PlaceUnderCursor(pin);
            Assert.True(Press(pin, Key.Space));
            // A dispatcher turn here could refresh the sample through a synthetic MouseMove.
            foreach (var key in new[] { Key.M, Key.F2, Key.D2, Key.F2, Key.F3, Key.F2, Key.D1, Key.F2 })
                Assert.True(Press(pin, key));
            Assert.Equal(["#FFFFFF", "#00AAFF", "#00aaff", "#ffffff"], writes);
            Assert.True(Press(pin, Key.Escape));
            Assert.True(pin.IsVisible);
            Assert.False(Press(pin, Key.F2));
            Assert.Equal(4, writes.Count);
            Assert.Same(animation, pin.Snapshot().Animation);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task ColorCopyRequiresAFreshPressAfterALongRunningCopy() => StaThread.Run(() =>
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = new List<string>();
        var pins = new PinWindows { CopyImage = (_, _) => pending.Task, CopyText = writes.Add };
        try
        {
            var pin = pins.Add(new Whiteboard(128, 96, false).Create(), NativeDesktop.CursorPosition());
            PlaceUnderCursor(pin);
            Assert.True(Press(pin, Key.M));
            var copy = pin.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, Pinora.App.Ui.CopyDisplayedPixelsCtrlC));
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(Pinora.App.Ui.PinoraWorkingDialog, pin.Title);

            void F2(RoutedEvent action, bool repeat = false)
            {
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(pin)!, 0, Key.F2)
                    { RoutedEvent = action, Source = pin };
                InputManager.Current.ProcessInput(key);
                Assert.Equal(repeat, key.IsRepeat);
                if (action == Keyboard.PreviewKeyDownEvent) Assert.True(key.Handled);
            }

            F2(Keyboard.PreviewKeyDownEvent);
            pending.SetResult();
            StaThread.Until(() => pin.Title != Pinora.App.Ui.PinoraWorkingDialog);
            F2(Keyboard.PreviewKeyDownEvent, repeat: true);
            Assert.Empty(writes);
            F2(Keyboard.PreviewKeyUpEvent);
            F2(Keyboard.PreviewKeyDownEvent);
            F2(Keyboard.PreviewKeyDownEvent, repeat: true);
            Assert.Equal("#FFFFFF", Assert.Single(writes));
        }
        finally
        {
            pending.TrySetResult();
            pins.CloseAll();
        }
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task ReleasingControlWhileF2IsHeldCannotCopyColorAgain(bool busy, bool controlFirst) =>
        StaThread.Run(() =>
        {
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var writes = new List<string>();
            var pins = new PinWindows { CopyImage = (_, _) => pending.Task, CopyText = writes.Add };
            try
            {
                var pin = pins.Add(new Whiteboard(128, 96, false).Create(), NativeDesktop.CursorPosition());
                PlaceUnderCursor(pin);
                Assert.True(Press(pin, Key.M));
                var target = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
                if (busy)
                {
                    var copy = pin.ContextMenu!.Items.OfType<MenuItem>()
                        .Single(i => Equals(i.Header, Ui.CopyDisplayedPixelsCtrlC));
                    copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Equal(Ui.PinoraWorkingDialog, pin.Title);
                }

                if (controlFirst) Send(target, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
                Send(target, Key.F2, controlFirst ? ModifierKeys.Control : ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
                string[] expected = busy || controlFirst ? [] : ["#FFFFFF"];
                Assert.Equal(expected, writes);
                if (!controlFirst) Send(target, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent, Key.F2);
                Send(target, Key.LeftCtrl, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, Key.F2);
                if (busy)
                {
                    WithKeys(ModifierKeys.None, () =>
                    {
                        pending.SetResult();
                        StaThread.Until(() => pin.Title != Ui.PinoraWorkingDialog);
                    }, Key.F2);
                }
                Assert.Equal(expected, writes);

                // WPF cleared its repeat flag when Ctrl came up, but F2 has never been released.
                var held = Send(target, Key.F2, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
                Assert.False(held.IsRepeat);
                Assert.Equal(expected, writes);
                Send(target, Key.F2, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
                Assert.Equal(expected, writes);
                Send(target, Key.F2, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
                Assert.Equal(expected.Append("#FFFFFF"), writes);
                Send(target, Key.F2, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
            }
            finally
            {
                pending.TrySetResult();
                pins.CloseAll();
            }
        });

    [Fact]
    public Task HeldMDoesNotEnablePinSamplingWhenControlIsReleased() => StaThread.Run(() =>
    {
        var writes = new List<string>();
        var pins = new PinWindows { CopyText = writes.Add };
        try
        {
            var pin = pins.Add(new Whiteboard(128, 96, false).Create(), NativeDesktop.CursorPosition());
            PlaceUnderCursor(pin);
            var target = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
            Send(target, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            Send(target, Key.M, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
            Send(target, Key.LeftCtrl, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, Key.M);
            var held = Send(target, Key.M, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
            Assert.False(held.IsRepeat);
            Send(target, Key.M, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
            Assert.False(Press(pin, Key.F2));
            Assert.Empty(writes);
            Assert.True(Send(target, Key.M, ModifierKeys.None, Keyboard.PreviewKeyDownEvent).Handled);
            Send(target, Key.M, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
            Assert.True(Press(pin, Key.F2));
            Assert.Equal("#FFFFFF", Assert.Single(writes));
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData(Key.L)]
    [InlineData(Key.D1)]
    public Task CopyKeepsWorkingTitleUntilF2CanReadAgain(Key change) => StaThread.Run(() =>
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = new List<string>();
        var pins = new PinWindows { CopyImage = (_, _) => pending.Task, CopyText = writes.Add };
        try
        {
            var pin = pins.Add(new Whiteboard(128, 96, false).Create(), NativeDesktop.CursorPosition());
            PlaceUnderCursor(pin);
            Assert.True(Press(pin, Key.M));
            var copy = pin.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, Ui.CopyDisplayedPixelsCtrlC));
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(Ui.PinoraWorkingDialog, pin.Title);
            Assert.True(Press(pin, change));
            Assert.Equal(Ui.PinoraWorkingDialog, pin.Title);
            var peer = Assert.IsAssignableFrom<WindowAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(pin));
            Assert.Equal(Ui.PinoraWorkingDialog, peer.GetName());
            Assert.True(Press(pin, Key.F2));
            Assert.Empty(writes);
            pending.SetResult();
            StaThread.Until(() => pin.Title != Ui.PinoraWorkingDialog);
            Assert.Contains(change == Key.L ? Ui.Locked : 1d.ToString("P0"), pin.Title);
            Assert.Equal(pin.Title, peer.GetName());
            Assert.Empty(writes);
            Assert.True(Press(pin, Key.F2));
            Assert.Equal("#FFFFFF", Assert.Single(writes));
        }
        finally
        {
            pending.TrySetResult();
            pins.CloseAll();
        }
    });

    [Fact]
    public Task InlineEditorKeepsItsPinNameLiveButOwnsOutputUntilClosed() => StaThread.Run(() =>
    {
        int outputs = 0;
        var pins = new PinWindows { Output = (_, _) => outputs++ };
        try
        {
            var pin = pins.Add(new Whiteboard(240, 160, false).Create(), NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            pin.ToggleLock(notify: false);
            var peer = Assert.IsAssignableFrom<WindowAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(pin));
            Assert.Contains(Ui.Locked, pin.Title);
            Assert.Equal(pin.Title, peer.GetName());
            pin.Send(CaptureAction.Save);
            Assert.Equal(0, outputs);
            editor.Close();
            Assert.Contains(Ui.Locked, peer.GetName());
            pin.Send(CaptureAction.Save);
            Assert.Equal(1, outputs);
        }
        finally { pins.CloseAll(); }
    });

    [Fact]
    public Task FirstInvertedTitleAlreadyAcceptsTheRenderedImage() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var outputs = new List<(CaptureAction Action, BitmapSource Image)>();
        var pins = new PinWindows { Output = (action, image) => outputs.Add((action, image)) };
        var source = new Whiteboard(128, 96, false).Create();
        var pin = pins.Add(source, NativeDesktop.CursorPosition());
        var title = DependencyPropertyDescriptor.FromProperty(Window.TitleProperty, typeof(PinWindow));
        bool observed = false;
        void Changed(object? sender, EventArgs e)
        {
            if (observed || !pin.Title.Contains(Ui.InvertLabel, StringComparison.Ordinal)) return;
            observed = true;
            // Observe the first notification synchronously, before the dispatcher can run another input turn.
            pin.Send(CaptureAction.Save);
        }
        title.AddValueChanged(pin, Changed);
        try
        {
            Assert.True(Press(pin, Key.D6));
            StaThread.Until(() => observed);
            var output = Assert.Single(outputs);
            Assert.Equal(CaptureAction.Save, output.Action);
            byte[] pixel = new byte[4];
            output.Image.CopyPixels(new Int32Rect(64, 48, 1, 1), pixel, 4, 0);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixel);
            Assert.Same(source, pin.Snapshot().Image);
        }
        finally
        {
            title.RemoveValueChanged(pin, Changed);
            pins.CloseAll();
        }
    });

    [Fact]
    public Task StationaryPointerAfterInversionUsesTheDisplayedPixels() => StaThread.Run(() =>
    {
        var writes = new List<string>();
        var pins = new PinWindows { CopyText = writes.Add };
        try
        {
            var source = new Whiteboard(128, 96, false).Create();
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            PlaceUnderCursor(pin);
            Assert.True(Press(pin, Key.M));
            Assert.True(Press(pin, Key.F2));
            Assert.True(Press(pin, Key.D6));
            StaThread.Until(() => pin.Title != Pinora.App.Ui.PinoraWorkingDialog);
            Assert.True(Press(pin, Key.F2));
            Assert.Equal(["#FFFFFF", "#000000"], writes);
            Assert.Same(source, pin.Snapshot().Image);
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData("move")]
    [InlineData("hide")]
    [InlineData("minimize")]
    [InlineData("scrollbar")]
    public Task UnavailableImageDoesNotCopyTheLastSample(string change) => StaThread.Run(() =>
    {
        var writes = new List<string>();
        var pins = new PinWindows { CopyText = writes.Add };
        try
        {
            var point = NativeDesktop.CursorPosition();
            var source = new Whiteboard(800, 600, false).Create();
            var pin = pins.Add(source, point);
            var handle = new WindowInteropHelper(pin).Handle;
            var bounds = PinDesktop.Bounds(handle)!.Value;
            NativeDesktop.PlaceWindow(handle, bounds with { Width = bounds.Width / 2, Height = bounds.Height / 2 });
            PlaceUnderCursor(pin);
            Assert.True(Press(pin, Key.M));
            Assert.True(Press(pin, Key.F2));
            Assert.Equal("#FFFFFF", Assert.Single(writes));

            if (change == "hide")
            {
                pin.Hide();
                Assert.False(pin.IsVisible);
            }
            else if (change == "minimize")
            {
                pin.WindowState = WindowState.Minimized;
                Assert.Equal(WindowState.Minimized, pin.WindowState);
            }
            else if (change == "scrollbar") PlaceScrollBarUnderCursor(pin);
            else
            {
                var work = NativeDesktop.EnumerateMonitors().First(m => m.Bounds.Contains(point)).WorkArea;
                bounds = PinDesktop.Bounds(handle)!.Value;
                int x = point.X < work.X + work.Width / 2 ? work.Right - bounds.Width : work.X;
                NativeDesktop.PlaceWindow(handle, bounds with { X = x, Y = work.Y });
            }
            Assert.True(Press(pin, Key.F2));
            Assert.Single(writes);
        }
        finally { pins.CloseAll(); }
    });

    private static void PlaceScrollBarUnderCursor(PinWindow pin)
    {
        Assert.True(Press(pin, Key.D1));
        pin.UpdateLayout();
        var body = (Grid)((Grid)pin.Content).Children[0];
        var viewport = body.Children.OfType<ScrollViewer>().Single();
        var image = (Image)viewport.Content;
        var bar = Assert.IsType<ScrollBar>(viewport.Template.FindName("PART_VerticalScrollBar", viewport));
        Assert.True(bar.IsVisible);
        var center = bar.PointToScreen(new(bar.ActualWidth / 2, bar.ActualHeight / 2));
        var point = NativeDesktop.CursorPosition();
        var handle = new WindowInteropHelper(pin).Handle;
        var bounds = PinDesktop.Bounds(handle)!.Value;
        NativeDesktop.PlaceWindow(handle, bounds with
        {
            X = bounds.X + point.X - (int)Math.Round(center.X),
            Y = bounds.Y + point.Y - (int)Math.Round(center.Y)
        });

        // The underlying image still has a pixel here, but the scrollbar owns this point.
        var cursor = new Point(point.X, point.Y);
        Assert.True(new Rect(image.RenderSize).Contains(image.PointFromScreen(cursor)));
        var hit = Assert.IsAssignableFrom<Visual>(viewport.InputHitTest(viewport.PointFromScreen(cursor)));
        Assert.True(hit == bar || bar.IsAncestorOf(hit));
    }
}
