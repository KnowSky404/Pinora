using System.Windows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal static class DisplayProjection
{
    internal static Rect Outline(PixelRect display, PixelRect region, DpiScale dpi, double thickness)
    {
        var edge = new Rect((region.X - display.X) / dpi.DpiScaleX, (region.Y - display.Y) / dpi.DpiScaleY,
            region.Width / dpi.DpiScaleX, region.Height / dpi.DpiScaleY);
        double inset = System.Math.Min(thickness / 2, System.Math.Min(edge.Width, edge.Height) / 3);
        edge.Inflate(-inset, -inset);
        return edge;
    }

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
