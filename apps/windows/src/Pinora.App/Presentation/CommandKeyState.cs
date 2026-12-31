using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Pinora.App.Presentation;

// WPF resets IsRepeat after any key-up. Keep only the action keys that are
// physically down, scoped to the windows that participate in the same command.
internal sealed class CommandKeyState
{
    private readonly HashSet<Key> held = [];

    internal void Attach(Window window)
    {
        window.PreviewKeyUp += Release;
        // A disabled window or another application may receive the key-up instead.
        window.Activated += (_, _) => held.RemoveWhere(Keyboard.IsKeyUp);
        window.IsEnabledChanged += (_, _) =>
        {
            if (window.IsEnabled) held.RemoveWhere(Keyboard.IsKeyUp);
        };
    }

    // Popups have a separate input route. Keep releases paired even when
    // navigation moves focus into or out of a menu during a press.
    internal void Attach(ContextMenu menu)
    {
        menu.PreviewKeyUp += Release;
        menu.PreviewKeyDown += (_, e) =>
        {
            bool repeat = IsRepeat(e);
            if (e.Key is Key.Enter or Key.Space && (repeat || Keyboard.Modifiers != ModifierKeys.None) ||
                e.Key == Key.Escape && repeat)
                e.Handled = true;
        };
    }

    private void Release(object sender, KeyEventArgs e) => held.Remove(ShortcutKeys.EventKey(e));

    internal bool IsRepeat(KeyEventArgs e)
    {
        var key = ShortcutKeys.EventKey(e);
        if (key is Key.Enter or Key.Space or Key.Escape or Key.C or Key.E or Key.S or Key.Q or Key.P or Key.T
            or Key.O or Key.B or Key.L or Key.M or Key.F2 or Key.Delete or Key.Back)
        {
            // A routed command without a physical key-down has no matching key-up.
            if (e.IsDown && !held.Add(key)) return true;
        }
        return e.IsRepeat;
    }
}
