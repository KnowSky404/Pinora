using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using static Pinora.Windows.Tests.CommandKeyInput;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class OverlayCommandReleaseTests
{
    private static PixelRect Area(OverlayWindow window) =>
        new(window.Display.X + 25, window.Display.Y + 12, 230, 85);

    private static Task Check(Action<SelectionSession, OverlayWindow[], List<CaptureAction>, Task<Selection?>> verify,
        bool twoWindows = false, bool replay = false, Action<string>? copyColor = null) => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var frames = Enumerable.Range(0, twoWindows ? 2 : 1).Select(index =>
        {
            var bounds = new PixelRect(work.X + index * 380, work.Y, 380, 300);
            return new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        }).ToArray();
        // No output controller or desktop capture. Only inspect the selection and dispatched commands.
        using var session = new SelectionSession(frames, frames.Select(FrameBitmap.Create).ToArray(),
            cursorPosition: () => new(work.X + 25, work.Y + 12),
            preferences: new() { SmartWindowSelection = false },
            imagesToReplay: replay ? [new(new Whiteboard(48, 60, false).Create(), DateTime.Now)] : null)
        {
            CopyColor = copyColor ?? (_ => throw new InvalidOperationException("Unexpected color copy"))
        };
        var result = session.Interact(Stopwatch.GetTimestamp());
        var windows = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(source => source.Dispatcher == Dispatcher.CurrentDispatcher)
            .Select(source => source.RootVisual).OfType<OverlayWindow>().OrderBy(w => w.Display.X).ToArray();
        Assert.Equal(frames.Length, windows.Length);
        List<CaptureAction> actions = [];
        foreach (var overlay in windows) overlay.Confirmed += actions.Add;
        Assert.True(session.Resize(Area(windows[0])));
        windows[0].UpdateLayout();
        verify(session, windows, actions, result);
    });

    [Fact]
    public Task OneEscapeLeavesExactFieldsWithoutCancelingTheSelection() =>
        Check((_, windows, actions, result) =>
        {
            var overlay = windows[0];
            Down(Copy(overlay), Key.G);
            var field = Assert.IsType<TextBox>(Keyboard.FocusedElement);
            Up(field, Key.G);
            Assert.True(Down(field, Key.Escape).Handled);
            Assert.False(overlay.EditingSize);
            var copy = Copy(overlay);
            Down(copy, Key.LeftShift, ModifierKeys.Shift, Key.Escape);
            Up(copy, Key.LeftShift, ModifierKeys.None, Key.Escape);
            Assert.False(Down(copy, Key.Escape).IsRepeat);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
            Up(copy, Key.Escape);
            Down(copy, Key.Escape);
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Null(result.GetAwaiter().GetResult());
        });

    [Fact]
    public Task ReleasingShiftWithEscapeHeldKeepsTheOpenMenuUntilAFreshPress() =>
        Check((_, windows, actions, result) =>
        {
            var overlay = windows[0];
            var strip = Assert.IsType<ToolbarStrip>(Copy(overlay).Parent);
            var more = strip.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "CaptureMore");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = overlay.MoreMenu;
            try
            {
                overlay.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var item = menu.Items.OfType<MenuItem>().Single(i =>
                    AutomationProperties.GetAutomationId(i) == "CaptureQuickSaveMenuItem");
                Assert.True(item.Focus());
                Down(item, Key.LeftShift, ModifierKeys.Shift);
                Assert.True(Down(item, Key.Escape, ModifierKeys.Shift).Handled);
                Up(item, Key.LeftShift, ModifierKeys.None, Key.Escape);
                Assert.False(Down(item, Key.Escape).IsRepeat);
                Assert.True(menu.IsOpen);
                Up(item, Key.Escape);
                Down(item, Key.Escape);
                Assert.False(menu.IsOpen);
                Assert.Empty(actions);
                Assert.False(result.IsCompleted);
            }
            finally { menu.IsOpen = false; }
        });

    private static Button Copy(OverlayWindow window)
    {
        var button = Assert.IsType<Button>(Keyboard.FocusedElement);
        Assert.Same(window, Window.GetWindow(button));
        Assert.Equal("CaptureCopy", AutomationProperties.GetAutomationId(button));
        return button;
    }

    private static KeyEventArgs Down(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None,
        params Key[] held) => Send(target, key, modifiers, Keyboard.PreviewKeyDownEvent, held);

    private static void Up(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None,
        params Key[] held) => Send(target, key, modifiers, Keyboard.PreviewKeyUpEvent, held);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task OverlayColorCopyNeedsANewPressAfterControlIsReleased(bool modified, bool busy)
    {
        var attempts = new List<string>();
        return Check((session, windows, actions, result) =>
        {
            var copy = Copy(windows[0]);
            Down(copy, Key.M);
            Up(copy, Key.M);
            Assert.NotNull(session.ProbePoint);
            if (modified)
            {
                Down(copy, Key.LeftCtrl, ModifierKeys.Control);
                Down(copy, Key.F2, ModifierKeys.Control, Key.LeftCtrl);
            }
            else
            {
                Assert.True(Down(copy, Key.F2).Handled);
                Down(copy, Key.LeftCtrl, ModifierKeys.Control, Key.F2);
            }
            int initial = modified ? 0 : 1;
            Assert.Equal(initial, attempts.Count);
            busy = false;
            Up(copy, Key.LeftCtrl, ModifierKeys.None, Key.F2);
            // WPF has reset its repeat flag despite the uninterrupted F2 press.
            var continued = Down(copy, Key.F2);
            Assert.False(continued.IsRepeat);
            Assert.True(continued.Handled);
            Assert.Equal(initial, attempts.Count);
            Up(copy, Key.F2);
            Assert.True(Down(copy, Key.F2).Handled);
            Up(copy, Key.F2);
            Assert.Equal(initial + 1, attempts.Count);
            Assert.All(attempts, value => Assert.Equal("#000000", value));
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
        }, copyColor: value =>
        {
            attempts.Add(value);
            if (busy) throw new ExternalException();
        });
    }

    [Theory]
    [InlineData(Key.M)]
    [InlineData(Key.Back)]
    public Task ReleasingControlDoesNotChangeTheLoupeOrResetTheRegion(Key key) =>
        Check((_, windows, actions, result) =>
        {
            var overlay = windows[0];
            var copy = Copy(overlay);
            var commands = new List<Key>();
            overlay.ToolRequested += commands.Add;
            Down(copy, Key.LeftCtrl, ModifierKeys.Control);
            Down(copy, key, ModifierKeys.Control, Key.LeftCtrl);
            Up(copy, Key.LeftCtrl, ModifierKeys.None, key);
            var continued = Down(copy, key);
            Assert.False(continued.IsRepeat);
            Assert.DoesNotContain(key, commands);
            Assert.Same(copy, Copy(overlay));
            Up(copy, key);
            Assert.True(Down(copy, key).Handled);
            Assert.Single(commands, command => command == key);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
        });

    [Fact]
    public Task LoupeMenuIgnoresHeldMButAcceptsAFreshPress() =>
        Check((session, windows, actions, result) =>
        {
            var overlay = windows[0];
            var strip = Assert.IsType<ToolbarStrip>(Copy(overlay).Parent);
            var toggle = strip.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "CaptureMagnifier");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = overlay.LoupeMenu;
            try
            {
                overlay.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(menu.IsOpen);
                var item = Assert.IsType<MenuItem>(menu.Items[0]);
                Assert.True(item.Focus());
                Down(item, Key.LeftCtrl, ModifierKeys.Control);
                Down(item, Key.M, ModifierKeys.Control, Key.LeftCtrl);
                Up(item, Key.LeftCtrl, ModifierKeys.None, Key.M);
                var held = Down(item, Key.M);
                Assert.False(held.IsRepeat);
                Assert.True(held.Handled);
                Assert.True(menu.IsOpen);
                Assert.NotNull(session.ProbePoint);
                Up(item, Key.M);
                Assert.True(Down(item, Key.M).Handled);
                Assert.False(menu.IsOpen);
                Assert.Null(session.ProbePoint);
                Assert.Empty(actions);
                Assert.False(result.IsCompleted);
            }
            finally { menu.IsOpen = false; }
        });

    [Theory]
    [InlineData(Key.Q, Key.LeftCtrl, nameof(CaptureAction.QuickSave))]
    [InlineData(Key.P, Key.LeftCtrl, nameof(CaptureAction.Pin))]
    [InlineData(Key.C, Key.LeftShift, nameof(CaptureAction.Copy))]
    [InlineData(Key.Enter, Key.LeftCtrl, nameof(CaptureAction.Copy))]
    [InlineData(Key.Space, Key.LeftCtrl, nameof(CaptureAction.Copy))]
    public Task ReleasingTheModifierDoesNotAcceptTheHeldKey(Key key, Key modifier, string expected) =>
        Check((_, windows, actions, result) =>
        {
            var copy = Copy(windows[0]);
            var modifiers = modifier == Key.LeftCtrl ? ModifierKeys.Control : ModifierKeys.Shift;
            Down(copy, modifier, modifiers);
            Down(copy, key, modifiers);
            Assert.Empty(actions);
            Up(copy, modifier, ModifierKeys.None, key);
            var held = Down(copy, key);
            // WPF resets its repeat flag on the intervening key-up, even though this key is still down.
            Assert.False(held.IsRepeat);
            Up(copy, key);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);

            Down(copy, key);
            Up(copy, key);
            Assert.Equal(expected, Assert.Single(actions).ToString());
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(Area(windows[0]), result.GetAwaiter().GetResult()?.Bounds);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChangingShiftWithSaveHeldCannotDispatchASecondCommand(bool quick) =>
        Check((_, windows, actions, result) =>
        {
            var copy = Copy(windows[0]);
            const ModifierKeys both = ModifierKeys.Control | ModifierKeys.Shift;
            Down(copy, Key.LeftCtrl, ModifierKeys.Control);
            if (quick) Down(copy, Key.LeftShift, both);
            Down(copy, Key.S, quick ? both : ModifierKeys.Control);
            var expected = quick ? CaptureAction.QuickSave : CaptureAction.Save;
            Assert.Equal(expected, Assert.Single(actions));
            if (quick) Up(copy, Key.LeftShift, ModifierKeys.Control, Key.S);
            else Down(copy, Key.LeftShift, both, Key.S);
            var modifiers = quick ? ModifierKeys.Control : both;
            Assert.False(Down(copy, Key.S, modifiers).IsRepeat);
            Up(copy, Key.S, modifiers);
            if (!quick) Up(copy, Key.LeftShift, ModifierKeys.Control);
            Up(copy, Key.LeftCtrl);
            Assert.Equal(expected, Assert.Single(actions));
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(expected, result.GetAwaiter().GetResult()?.Action);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReselectingWhileQIsHeldDoesNotQuickSaveTheNewRegion(bool switchWindow) =>
        Check((session, windows, actions, result) =>
        {
            var first = Copy(windows[0]);
            Down(first, Key.LeftCtrl, ModifierKeys.Control);
            Down(first, Key.Q, ModifierKeys.Control);
            Up(first, Key.LeftCtrl, ModifierKeys.None, Key.Q);
            Down(first, Key.Back, ModifierKeys.None, Key.Q);
            Assert.False(first.IsVisible);
            var area = Area(windows[^1]) with { Height = 120 };
            WithKeys(ModifierKeys.None, () => Assert.True(session.Resize(area)), Key.Q, Key.Back);
            var target = Copy(windows[^1]);
            Up(target, Key.Back, ModifierKeys.None, Key.Q);
            Assert.False(Down(target, Key.Q).IsRepeat);
            Up(target, Key.Q);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
            Down(target, Key.Q);
            Up(target, Key.Q);
            Assert.Equal(CaptureAction.QuickSave, Assert.Single(actions));
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(area, result.GetAwaiter().GetResult()?.Bounds);
        }, switchWindow);

    [Fact]
    public Task ActivationKeepsOnlyCommandsStillPhysicallyDown() =>
        Check((session, windows, actions, result) =>
        {
            var first = Copy(windows[0]);
            Down(first, Key.LeftCtrl, ModifierKeys.Control);
            Down(first, Key.Q, ModifierKeys.Control);
            Down(first, Key.P, ModifierKeys.Control, Key.Q);
            Up(first, Key.LeftCtrl, ModifierKeys.None, Key.Q, Key.P);
            // Q was released outside the window. P stays down while the other overlay activates.
            WithKeys(ModifierKeys.None, () => Assert.True(session.Resize(Area(windows[1]))), Key.P);
            var target = Copy(windows[1]);
            Assert.False(Down(target, Key.P).IsRepeat);
            Up(target, Key.P);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
            Down(target, Key.Q);
            Up(target, Key.Q);
            Assert.Equal(CaptureAction.QuickSave, Assert.Single(actions));
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(Area(windows[1]), result.GetAwaiter().GetResult()?.Bounds);
        }, twoWindows: true);

    private static void HoldQAfterControl(UIElement target)
    {
        Down(target, Key.LeftCtrl, ModifierKeys.Control);
        Down(target, Key.Q, ModifierKeys.Control);
        Up(target, Key.LeftCtrl, ModifierKeys.None, Key.Q);
    }

    private static void OpenReplay(SelectionSession session, Button copy, Key[] held,
        Action<HistoryReplay, Button> check)
    {
        var owner = Window.GetWindow(copy);
        bool timedOut = false;
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        watchdog.Tick += (_, _) => { timedOut = true; session.Cancel(); };
        var scheduled = owner.Dispatcher.InvokeAsync(() =>
        {
            var dialog = Assert.Single(owner.OwnedWindows.OfType<HistoryReplay>());
            try
            {
                var bar = Assert.Single(((DockPanel)dialog.Content).Children.OfType<WrapPanel>());
                var target = bar.Children.OfType<Button>().First();
                Assert.True(target.Focus());
                Up(target, Key.PageUp, ModifierKeys.None, held);
                check(dialog, target);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        watchdog.Start();
        try
        {
            // The real Page Up handler blocks in ShowDialog until the scheduled input closes it.
            Assert.True(Down(copy, Key.PageUp, ModifierKeys.None, held).Handled);
            Assert.True(scheduled.Task.IsCompleted);
            scheduled.Task.GetAwaiter().GetResult();
            Assert.False(timedOut);
        }
        finally
        {
            watchdog.Stop();
            if (!scheduled.Task.IsCompleted) scheduled.Abort();
        }
    }

    [Fact]
    public Task EnteringReplayWithQHeldCannotQuickSaveTheWholeHistoryImage() =>
        Check((session, windows, actions, result) =>
        {
            var copy = Copy(windows[0]);
            HoldQAfterControl(copy);
            Assert.False(result.IsCompleted);
            var whole = new PixelRect(0, 0, 48, 60);
            OpenReplay(session, copy, [Key.Q], (dialog, target) =>
            {
                Assert.Equal(whole, dialog.Area);
                Assert.False(Down(target, Key.Q).IsRepeat);
                Assert.Null(dialog.Choice);
                Assert.True(dialog.IsVisible);
                Assert.False(result.IsCompleted);
                Up(target, Key.Q);
                Down(target, Key.Q);
                Assert.Equal(CaptureAction.QuickSave, dialog.Choice);
                Assert.False(dialog.IsVisible);
            });
            Assert.Empty(actions);
            Assert.True(result.IsCompletedSuccessfully);
            var choice = result.GetAwaiter().GetResult();
            Assert.Equal(CaptureAction.QuickSave, choice?.Action);
            Assert.Equal(whole, choice?.Bounds);
            Assert.NotNull(session.HistoryImage);
        }, replay: true);

    [Fact]
    public Task LeavingReplayWithQHeldCannotQuickSaveTheFrozenSelection() =>
        Check((session, windows, actions, result) =>
        {
            var copy = Copy(windows[0]);
            OpenReplay(session, copy, [], (dialog, target) =>
            {
                HoldQAfterControl(target);
                Assert.Null(dialog.Choice);
                Down(target, Key.Escape, ModifierKeys.None, Key.Q);
                Assert.False(dialog.IsVisible);
                Assert.Null(dialog.Choice);
            });
            WithKeys(ModifierKeys.None, () => Assert.True(copy.Focus()), Key.Q);
            Up(copy, Key.Escape, ModifierKeys.None, Key.Q);
            Assert.False(Down(copy, Key.Q).IsRepeat);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
            Assert.Null(session.HistoryImage);
            Up(copy, Key.Q);
            Down(copy, Key.Q);
            Up(copy, Key.Q);
            Assert.Equal(CaptureAction.QuickSave, Assert.Single(actions));
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(Area(windows[0]), result.GetAwaiter().GetResult()?.Bounds);
            Assert.Null(session.HistoryImage);
        }, replay: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ClosingExactFieldsWithQHeldCannotQuickSaveTheSelection(bool preset) =>
        Check((_, windows, actions, result) =>
        {
            var overlay = windows[0];
            Down(Copy(overlay), Key.G);
            Assert.True(overlay.EditingSize);
            var field = Assert.IsType<TextBox>(Keyboard.FocusedElement);
            Up(field, Key.G);
            if (preset)
            {
                var pair = Assert.IsType<StackPanel>(field.Parent);
                var form = Assert.IsType<RegionFields>(Assert.IsType<WrapPanel>(pair.Parent).Parent);
                var names = form.Children.OfType<WrapPanel>()
                    .SelectMany(row => row.Children.OfType<ComboBox>()).Single();
                names.Focus();
                Assert.True(names.IsKeyboardFocusWithin);
                Assert.False(names.IsDropDownOpen);
                Assert.True(form.PresetOwns(Key.Q));
            }
            var target = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
            HoldQAfterControl(target);
            Down(target, Key.Escape, ModifierKeys.None, Key.Q);
            Assert.False(overlay.EditingSize);
            var copy = Copy(overlay);
            Up(copy, Key.Escape, ModifierKeys.None, Key.Q);
            Assert.False(Down(copy, Key.Q).IsRepeat);
            Up(copy, Key.Q);
            Assert.Empty(actions);
            Assert.False(result.IsCompleted);
            Down(copy, Key.Q);
            Up(copy, Key.Q);
            Assert.Equal(CaptureAction.QuickSave, Assert.Single(actions));
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(Area(overlay), result.GetAwaiter().GetResult()?.Bounds);
        });

    [Fact]
    public Task ReleasingControlWithEnterHeldCannotActivateQuickSaveMenuItem() =>
        Check((_, windows, actions, result) =>
        {
            var overlay = windows[0];
            var strip = Assert.IsType<ToolbarStrip>(Copy(overlay).Parent);
            var more = strip.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "CaptureMore");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = overlay.MoreMenu;
            try
            {
                void Pump() => overlay.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Pump();
                Assert.True(menu.IsOpen);
                var item = menu.Items.OfType<MenuItem>().Single(i =>
                    AutomationProperties.GetAutomationId(i) == "CaptureQuickSaveMenuItem");
                Assert.True(item.Focus());
                Down(item, Key.LeftCtrl, ModifierKeys.Control);
                Assert.True(Down(item, Key.Enter, ModifierKeys.Control).Handled);
                Up(item, Key.LeftCtrl, ModifierKeys.None, Key.Enter);
                Assert.False(Down(item, Key.Enter).IsRepeat);
                // WPF can post the menu click after the key event returns.
                WithKeys(ModifierKeys.None, Pump, Key.Enter);
                Assert.Empty(actions);
                Assert.False(result.IsCompleted);
                Assert.True(menu.IsOpen);
                Up(item, Key.Enter);
                Down(item, Key.Enter);
                Pump();
                Assert.Equal(CaptureAction.QuickSave, Assert.Single(actions));
                Assert.True(result.IsCompletedSuccessfully);
                Assert.Equal(Area(overlay), result.GetAwaiter().GetResult()?.Bounds);
            }
            finally { menu.IsOpen = false; }
        });
}
