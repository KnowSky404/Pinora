using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;

namespace Pinora.App.Presentation;

// WPF resets IsRepeat after any key-up. Keep only the action keys that are
// physically down, scoped to the windows that participate in the same command.
internal sealed class CommandKeyState
{
    private readonly HashSet<Key> held = [];

    internal void Attach(Window window)
    {
        window.PreviewKeyUp += (_, e) => held.Remove(ShortcutKeys.EventKey(e));
        // A release in another application may not reach this window.
        window.Activated += (_, _) => held.RemoveWhere(Keyboard.IsKeyUp);
    }

    internal bool IsRepeat(KeyEventArgs e)
    {
        var key = ShortcutKeys.EventKey(e);
        if (key is Key.Enter or Key.Space or Key.C or Key.E or Key.S or Key.Q or Key.P or Key.T
            or Key.O or Key.B or Key.L or Key.Delete or Key.Back)
        {
            // A routed command without a physical key-down has no matching key-up.
            if (e.IsDown && !held.Add(key)) return true;
        }
        return e.IsRepeat;
    }
}
