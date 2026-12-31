using System;

namespace Pinora.App;

internal enum ShortcutTarget { Capture, PinClipboard }

internal sealed class ShortcutRegistrationException(ShortcutTarget target, string shortcut) : Exception
{
    internal ShortcutTarget Target { get; } = target;
    internal string Shortcut { get; } = shortcut;
}
