using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Input;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal static class ShortcutKeys
{
    private static readonly Dictionary<string, Key> Special = new()
    {
        ["Space"] = Key.Space, ["Tab"] = Key.Tab, ["Enter"] = Key.Enter, ["Backspace"] = Key.Back,
        ["Delete"] = Key.Delete, ["Insert"] = Key.Insert, ["Home"] = Key.Home, ["End"] = Key.End,
        ["PageUp"] = Key.PageUp, ["PageDown"] = Key.PageDown, ["PrintScreen"] = Key.PrintScreen,
        ["ArrowUp"] = Key.Up, ["ArrowDown"] = Key.Down, ["ArrowLeft"] = Key.Left, ["ArrowRight"] = Key.Right,
        ["Minus"] = Key.OemMinus, ["Equal"] = Key.OemPlus, ["BracketLeft"] = Key.OemOpenBrackets,
        ["BracketRight"] = Key.OemCloseBrackets, ["Backslash"] = Key.OemPipe, ["Semicolon"] = Key.OemSemicolon,
        ["Quote"] = Key.OemQuotes, ["Comma"] = Key.OemComma, ["Period"] = Key.OemPeriod,
        ["Slash"] = Key.OemQuestion, ["Backquote"] = Key.OemTilde
    };

    internal static Key EventKey(KeyEventArgs e) => e.Key switch
    {
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.System => e.SystemKey,
        _ => e.Key
    };

    internal static Key ToKey(CaptureShortcut shortcut) => Special.TryGetValue(shortcut.Code, out var key)
        ? key : shortcut.Code[0] switch
        {
            'D' => Key.D0 + (shortcut.Code[^1] - '0'),
            'K' => Key.A + (shortcut.Code[^1] - 'A'),
            _ => Enum.Parse<Key>(shortcut.Code)
        };

    internal static string FromKey(Key key) => Special.FirstOrDefault(pair => pair.Value == key).Key
        ?? throw new InvalidDataException("Unsupported key.");
}
