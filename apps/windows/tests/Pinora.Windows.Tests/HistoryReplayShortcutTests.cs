using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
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
        var older = new Whiteboard(120, 80, false).Create();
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

    private static bool Press(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        Assert.Same(target, Keyboard.FocusedElement);
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        var original = new byte[256];
        Assert.True(GetKeyboardState(original));
        var keys = new byte[256];
        if (modifiers.HasFlag(ModifierKeys.Control)) keys[0x11] = keys[0xa2] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Shift)) keys[0x10] = keys[0xa0] = 0x80;
        try
        {
            Assert.True(SetKeyboardState(keys));
            Assert.Equal(modifiers, Keyboard.Modifiers);
            target.RaiseEvent(args);
        }
        finally { Assert.True(SetKeyboardState(original)); }
        return args.Handled;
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
    [InlineData(Key.P, ModifierKeys.Control, false)]
    [InlineData(Key.O, ModifierKeys.Control, false)]
    [InlineData(Key.E, ModifierKeys.Control, false)]
    [InlineData(Key.B, ModifierKeys.Control, false)]
    [InlineData(Key.C, ModifierKeys.Shift, false)]
    [InlineData(Key.S, ModifierKeys.Shift, false)]
    [InlineData(Key.C, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.Enter, ModifierKeys.Control, false)]
    [InlineData(Key.Enter, ModifierKeys.Shift, false)]
    public Task UnexpectedChordsKeepTheImageAndCrop(Key key, ModifierKeys modifiers, bool whole) => Replay(viewer =>
    {
        var source = viewer.SourceImage;
        if (!whole) viewer.Select(new(20, 14), new(9, 4));
        Press(viewer, key, modifiers);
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
        Assert.True(Press(viewer, Key.T, ModifierKeys.Control));
        Assert.Equal(CaptureAction.Pin, viewer.Choice);
        Assert.False(viewer.IsVisible);
    });
}
