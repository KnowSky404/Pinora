using System.Windows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal static class DisplayProjection
{
    // Subtract the physical display origin before applying that HWND's DPI.
    public static Rect ToLocalDips(PixelRect display, PixelRect region, DpiScale dpi)
    {
        PixelRect visible = display.Intersect(region);
        if (visible.IsEmpty)
            return Rect.Empty;

        return new Rect((visible.X - display.X) / dpi.DpiScaleX,
            (visible.Y - display.Y) / dpi.DpiScaleY,
            visible.Width / dpi.DpiScaleX, visible.Height / dpi.DpiScaleY);
    }
}
