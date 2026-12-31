using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Xunit;

namespace Pinora.Windows.Tests;

// Simulate only the STA thread's key state, including keys held across focus changes.
internal static class CommandKeyInput
{
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    internal static void WithKeys(ModifierKeys modifiers, Action action, params Key[] stillDown)
    {
        var original = new byte[256];
        Assert.True(GetKeyboardState(original));
        var keys = new byte[256];
        if (modifiers.HasFlag(ModifierKeys.Control)) keys[0x11] = keys[0xa2] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Shift)) keys[0x10] = keys[0xa0] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Alt)) keys[0x12] = keys[0xa4] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Windows)) keys[0x5b] = 0x80;
        foreach (var key in stillDown) keys[KeyInterop.VirtualKeyFromKey(key)] = 0x80;
        try
        {
            Assert.True(SetKeyboardState(keys));
            Assert.Equal(modifiers, Keyboard.Modifiers);
            action();
        }
        finally { Assert.True(SetKeyboardState(original)); }
    }

    internal static KeyEventArgs Send(UIElement target, Key key, ModifierKeys modifiers,
        RoutedEvent phase, params Key[] stillDown)
    {
        Assert.Same(target, Keyboard.FocusedElement);
        Assert.True(phase == Keyboard.PreviewKeyDownEvent || phase == Keyboard.PreviewKeyUpEvent);
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = phase, Source = target };
        Key[] down = phase == Keyboard.PreviewKeyDownEvent ? [.. stillDown, key] : stillDown;
        WithKeys(modifiers, () => InputManager.Current.ProcessInput(args), down);
        return args;
    }
}
