using System.Diagnostics;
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
        bool twoWindows = false) => StaThread.Run(() =>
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
            preferences: new() { SmartWindowSelection = false });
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
}
