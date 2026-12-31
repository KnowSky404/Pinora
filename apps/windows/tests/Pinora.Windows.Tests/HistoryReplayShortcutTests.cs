using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class HistoryReplayShortcutTests
{
    private static Task Replay(Action<HistoryReplay> check) => StaThread.Run(() =>
    {
        var first = new Whiteboard(60, 40, true).Create();
        var pixels = new byte[120 * 80 * 4];
        new Random(27).NextBytes(pixels);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        var older = BitmapSource.Create(120, 80, 96, 96, PixelFormats.Bgra32, null, pixels, 120 * 4);
        older.Freeze();
        // No controller observes Choice, so even a failing case cannot output an image.
        var viewer = new HistoryReplay([new(first, DateTime.Now), new(older, DateTime.Now)])
            { Width = 540, Height = 360, Focusable = true };
        try
        {
            viewer.Show();
            Assert.True(viewer.Activate());
            Assert.Same(viewer, Keyboard.Focus(viewer));
            check(viewer);
        }
        finally { if (viewer.IsVisible) viewer.Close(); }
    });

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    private static bool Press(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None) =>
        Send(target, key, modifiers).Handled;

    private static KeyEventArgs Send(UIElement target, Key key, ModifierKeys modifiers,
        RoutedEvent? phase = null, Key? stillDown = null)
    {
        Assert.Same(target, Keyboard.FocusedElement);
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = phase ?? Keyboard.PreviewKeyDownEvent, Source = target };
        var original = new byte[256];
        Assert.True(GetKeyboardState(original));
        var keys = new byte[256];
        if (modifiers.HasFlag(ModifierKeys.Control)) keys[0x11] = keys[0xa2] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Shift)) keys[0x10] = keys[0xa0] = 0x80;
        if (phase == Keyboard.PreviewKeyDownEvent) keys[KeyInterop.VirtualKeyFromKey(key)] = 0x80;
        if (stillDown is { } held) keys[KeyInterop.VirtualKeyFromKey(held)] = 0x80;
        try
        {
            Assert.True(SetKeyboardState(keys));
            Assert.Equal(modifiers, Keyboard.Modifiers);
            if (phase == null) target.RaiseEvent(args);
            else InputManager.Current.ProcessInput(args);
        }
        finally { Assert.True(SetKeyboardState(original)); }
        return args;
    }

    private static Button FocusQuickSave(HistoryReplay viewer)
    {
        var bar = Assert.Single(((DockPanel)viewer.Content).Children.OfType<WrapPanel>());
        var button = bar.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == Ui.QuickSaveQ);
        Assert.True(button.Focus());
        return button;
    }

    [Theory]
    [InlineData(Key.Q, ModifierKeys.Control, true)]
    [InlineData(Key.Q, ModifierKeys.Control, false)]
    [InlineData(Key.Q, ModifierKeys.Shift, false)]
    [InlineData(Key.T, ModifierKeys.None, false)]
    [InlineData(Key.P, ModifierKeys.Control, false)]
    [InlineData(Key.O, ModifierKeys.Control, false)]
    [InlineData(Key.E, ModifierKeys.Control, false)]
    [InlineData(Key.B, ModifierKeys.Control, false)]
    [InlineData(Key.C, ModifierKeys.Shift, false)]
    [InlineData(Key.S, ModifierKeys.Shift, false)]
    [InlineData(Key.C, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.Enter, ModifierKeys.Control, false)]
    [InlineData(Key.Enter, ModifierKeys.Shift, false)]
    [InlineData(Key.Space, ModifierKeys.Control, false)]
    [InlineData(Key.Space, ModifierKeys.Shift, false)]
    public Task UnexpectedChordsKeepTheImageAndCrop(Key key, ModifierKeys modifiers, bool whole) => Replay(viewer =>
    {
        var source = viewer.SourceImage;
        if (!whole) viewer.Select(new(20, 14), new(9, 4));
        bool handled = Press(viewer, key, modifiers);
        if (key is Key.Enter or Key.Space) Assert.True(handled);
        Assert.Null(viewer.Choice);
        Assert.True(viewer.IsVisible);
        Assert.Same(source, viewer.SourceImage);
        Assert.Equal(whole ? new PixelRect(0, 0, 60, 40) : new PixelRect(9, 4, 12, 11), viewer.Area);
    });

    [Theory]
    [InlineData(Key.Enter, ModifierKeys.Control)]
    [InlineData(Key.Enter, ModifierKeys.Shift)]
    [InlineData(Key.Space, ModifierKeys.Control)]
    [InlineData(Key.Space, ModifierKeys.Shift)]
    public Task ModifiedActivationNeverReachesFocusedOutputButton(Key key, ModifierKeys modifiers) => Replay(viewer =>
    {
        viewer.Select(new(20, 14), new(9, 4));
        var button = FocusQuickSave(viewer);
        Assert.True(Press(button, key, modifiers));
        Assert.Null(viewer.Choice);
        Assert.True(viewer.IsVisible);
        Assert.Same(button, Keyboard.FocusedElement);
        Assert.Equal(new PixelRect(9, 4, 12, 11), viewer.Area);
    });

    [Fact]
    public Task ControlTUsesTheAdvertisedPinCommand() => Replay(viewer =>
    {
        Assert.True(Press(viewer, Key.PageUp));
        viewer.Select(new(20, 14), new(9, 4));
        Assert.True(Press(viewer, Key.T, ModifierKeys.Control));
        Assert.Equal(CaptureAction.Pin, viewer.Choice);
        Assert.False(viewer.IsVisible);
        CheckCrop(viewer);
    });

    [Theory]
    [InlineData(Key.Enter, ModifierKeys.None, nameof(CaptureAction.Copy))]
    [InlineData(Key.C, ModifierKeys.None, nameof(CaptureAction.Copy))]
    [InlineData(Key.C, ModifierKeys.Control, nameof(CaptureAction.Copy))]
    [InlineData(Key.E, ModifierKeys.None, nameof(CaptureAction.Edit))]
    [InlineData(Key.O, ModifierKeys.None, nameof(CaptureAction.Ocr))]
    [InlineData(Key.B, ModifierKeys.None, nameof(CaptureAction.Scan))]
    [InlineData(Key.Q, ModifierKeys.None, nameof(CaptureAction.QuickSave))]
    [InlineData(Key.S, ModifierKeys.Control | ModifierKeys.Shift, nameof(CaptureAction.QuickSave))]
    [InlineData(Key.S, ModifierKeys.None, nameof(CaptureAction.Save))]
    [InlineData(Key.S, ModifierKeys.Control, nameof(CaptureAction.Save))]
    [InlineData(Key.P, ModifierKeys.None, nameof(CaptureAction.Pin))]
    public Task SupportedCommandsUseTheDisplayedCrop(Key key, ModifierKeys modifiers, string action) => Replay(viewer =>
    {
        Assert.True(Press(viewer, Key.PageUp));
        viewer.Select(new(20, 14), new(9, 4));
        Assert.True(Press(viewer, key, modifiers));
        Assert.Equal(action, viewer.Choice?.ToString());
        Assert.False(viewer.IsVisible);
        CheckCrop(viewer);
    });

    private static void CheckCrop(HistoryReplay viewer)
    {
        Assert.Equal(1, viewer.Index);
        Assert.Equal(new PixelRect(9, 4, 12, 11), viewer.Area);
        var expected = new byte[12 * 11 * 4];
        viewer.SourceImage.CopyPixels(new Int32Rect(9, 4, 12, 11), expected, 12 * 4, 0);
        var crop = HistoryReplay.Crop(viewer.SourceImage, viewer.Area);
        Assert.Equal((12, 11), (crop.PixelWidth, crop.PixelHeight));
        var actual = new byte[expected.Length];
        crop.CopyPixels(actual, 12 * 4, 0);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public Task NavigationResetAndReturnOnlyAcceptTheirOwnModifiers() => Replay(viewer =>
    {
        viewer.Select(new(20, 14), new(9, 4));
        Press(viewer, Key.PageUp, ModifierKeys.Control);
        Press(viewer, Key.OemComma, ModifierKeys.Shift);
        Press(viewer, Key.A);
        Press(viewer, Key.Escape, ModifierKeys.Shift);
        Assert.True(viewer.IsVisible);
        Assert.Equal(0, viewer.Index);
        Assert.Equal(new PixelRect(9, 4, 12, 11), viewer.Area);
        Assert.True(Press(viewer, Key.A, ModifierKeys.Control));
        Assert.Equal(new PixelRect(0, 0, 60, 40), viewer.Area);
        Assert.True(Press(viewer, Key.PageUp));
        Assert.Equal(1, viewer.Index);
        Assert.True(Press(viewer, Key.PageDown));
        Assert.Equal(0, viewer.Index);
        Assert.True(Press(viewer, Key.OemComma));
        Assert.Equal(1, viewer.Index);
        Assert.True(Press(viewer, Key.OemPeriod));
        Assert.Equal(0, viewer.Index);
        Assert.True(Press(viewer, Key.Escape));
        Assert.False(viewer.IsVisible);
        Assert.Null(viewer.Choice);
    });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public Task ReleasingControlWhileHoldingActivationCannotTriggerTheButton(Key key) => Replay(viewer =>
    {
        var button = FocusQuickSave(viewer);
        var first = Send(button, key, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
        Assert.True(first.Handled);
        Assert.False(first.IsRepeat);
        var held = Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
        Assert.True(held.IsRepeat && held.Handled);
        Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
        Assert.Null(viewer.Choice);
        Assert.True(viewer.IsVisible);

        Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
        if (viewer.IsVisible) Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
        Assert.Equal(CaptureAction.QuickSave, viewer.Choice);
        Assert.False(viewer.IsVisible);
    });

    [Theory]
    [InlineData(Key.Q)]
    [InlineData(Key.P)]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public Task ReleasingModifierBeforeTheMainKeyCannotTurnAChordIntoOutput(Key key) => Replay(viewer =>
    {
        var button = FocusQuickSave(viewer);
        Send(button, Key.LeftCtrl, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
        Send(button, key, ModifierKeys.Control, Keyboard.PreviewKeyDownEvent);
        Assert.Null(viewer.Choice);
        Send(button, Key.LeftCtrl, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, stillDown: key);
        var held = Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
        Assert.Null(viewer.Choice);
        Assert.True(held.Handled);
        Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
        Assert.Null(viewer.Choice);
        Assert.True(viewer.IsVisible);
        Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
        if (viewer.IsVisible) Send(button, key, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
        Assert.Equal(key == Key.P ? CaptureAction.Pin : CaptureAction.QuickSave, viewer.Choice);
        Assert.False(viewer.IsVisible);
    });

    [Fact]
    public Task NavigationAndInputMethodKeysStayWithWpf() => Replay(viewer =>
    {
        var button = FocusQuickSave(viewer);
        Assert.False(Press(button, Key.Tab));
        Assert.False(Press(button, Key.Tab, ModifierKeys.Shift));
        Assert.False(Press(button, Key.System));
        Assert.False(Press(button, Key.ImeProcessed));
        // DeadCharProcessed is marked by WPF after construction. A physical
        // accent key and translated dead-key sequences also need layout tests.
        Assert.False(Press(button, Key.OemQuotes));
        Assert.True(viewer.IsVisible);
        Assert.Null(viewer.Choice);
    });

    [Fact]
    public Task DragKeepsTheCropAndBlocksButtonAndHotkeyOutput() => Replay(viewer =>
    {
        var box = Assert.Single(((DockPanel)viewer.Content).Children.OfType<Viewbox>());
        var view = Assert.Single(((Canvas)box.Child).Children.OfType<Image>());
        var button = FocusQuickSave(viewer);
        Assert.True(view.CaptureMouse());
        try
        {
            viewer.Select(new(20, 14), new(9, 4));
            Assert.True(Press(button, Key.Q));
            Assert.True(Press(button, Key.C, ModifierKeys.Control));
            Assert.True(Press(button, Key.Enter));
            Assert.True(Press(button, Key.Space));
            Assert.True(view.IsMouseCaptured);
            Assert.True(viewer.IsVisible);
            Assert.Null(viewer.Choice);
            Assert.Equal(new PixelRect(9, 4, 12, 11), viewer.Area);
        }
        finally { view.ReleaseMouseCapture(); }
    });
}
