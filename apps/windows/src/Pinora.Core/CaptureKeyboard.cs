namespace Pinora.Core;

public enum CaptureEscapeAction { Ignore, CloseSubmenu, CloseMenu, CancelCapture }

public static class CaptureKeyboard
{
    // Holding Escape must not unwind another layer after keyboard focus moves.
    public static CaptureEscapeAction Escape(bool isRepeat, bool menuOpen, bool submenuOpen)
    {
        if (isRepeat) return CaptureEscapeAction.Ignore;
        if (submenuOpen) return CaptureEscapeAction.CloseSubmenu;
        return menuOpen ? CaptureEscapeAction.CloseMenu : CaptureEscapeAction.CancelCapture;
    }
}
