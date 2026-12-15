namespace Pinora.Core;

// Keep the legacy key names in the wire format. Platform key codes belong to the Windows adapter.
public sealed record CaptureShortcut
{
    public string Code { get; }
    public bool Control { get; }
    public bool Alt { get; }
    public bool Windows { get; }
    public bool Shift { get; }

    private CaptureShortcut(string code, bool control, bool alt, bool shift, bool windows) =>
        (Code, Control, Alt, Shift, Windows) = (code, control, alt, shift, windows);

    public static CaptureShortcut Parse(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 80)
            throw new InvalidDataException("Missing or invalid shortcut.");
        string[] parts = value.Split('+');
        bool ctrl = false, alt = false, shift = false, win = false;
        foreach (string modifier in parts[..^1])
        {
            switch (modifier.ToLowerInvariant())
            {
                case "commandorcontrol" or "cmdorctrl" or "ctrl" or "control" when !ctrl:
                    ctrl = true;
                    break;
                case "alt" or "option" when !alt:
                    alt = true;
                    break;
                case "win" or "windows" or "super" or "meta" when !win:
                    win = true;
                    break;
                case "shift" when !shift:
                    shift = true;
                    break;
                default:
                    throw new InvalidDataException("Unsupported or repeated modifier.");
            }
        }

        string code = parts[^1];
        bool function = code is ['F', >= '1' and <= '9'] or ['F', '1', >= '0' and <= '9']
            or ['F', '2', >= '0' and <= '4'];
        bool standard = code is ['K', 'e', 'y', >= 'A' and <= 'Z'] or ['D', 'i', 'g', 'i', 't', >= '0' and <= '9'];
        standard |= code is "Space" or "Tab" or "Enter" or "Backspace" or "Delete" or "Insert" or "Home"
            or "End" or "PageUp" or "PageDown" or "ArrowUp" or "ArrowDown" or "ArrowLeft" or "ArrowRight"
            or "Minus" or "Equal" or "BracketLeft" or "BracketRight" or "Backslash" or "Semicolon" or "Quote"
            or "Comma" or "Period" or "Slash" or "Backquote";
        function |= code == "PrintScreen";
        // Leave shell shortcuts to Windows. RegisterHotKey is the final arbiter for other combinations.
        bool shell = win && (code is "KeyL" or "PrintScreen" || (!ctrl && !alt &&
            (code.StartsWith("Digit", StringComparison.Ordinal) ||
             code is "KeyA" or "KeyD" or "KeyE" or "KeyG" or "KeyH" or "KeyI" or "KeyM" or "KeyP"
                or "KeyR" or "KeyS" or "KeyU" or "KeyV" or "KeyX" or "KeyZ" or "Tab" or "Space"
                or "ArrowLeft" or "ArrowRight" or "ArrowUp" or "ArrowDown" or "Period" or "Semicolon")));
        if (shell || code == "F12" || (!function && (!standard || (!ctrl && !alt && !win))))
            throw new InvalidDataException("Unsupported or reserved shortcut.");
        return new(code, ctrl, alt, shift, win);
    }

    public static CaptureShortcut Digit(int digit) => Parse($"Control+Shift+Digit{digit}");

    public int? Preset => !Windows && Control && Shift && !Alt && Code.StartsWith("Digit", StringComparison.Ordinal)
        ? Code[^1] - '0' : null;

    private string Prefix => (Windows ? "Win+" : "") + (Control ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "");
    public string Serialize() => Prefix + Code;
    public override string ToString() => Prefix + (Code.StartsWith("Key", StringComparison.Ordinal) || Code.StartsWith("Digit", StringComparison.Ordinal)
        ? Code[^1].ToString() : Code);
}
