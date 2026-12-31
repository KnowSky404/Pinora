namespace Pinora.Core;

public readonly record struct DipRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Intersects(DipRect other) => !IsEmpty && !other.IsEmpty &&
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;
}

public static class CaptureChromeLayout
{
    public const double Gap = 8;

    public static DipRect Project(PixelRect display, PixelRect selection, double scaleX, double scaleY)
    {
        PixelRect visible = display.Intersect(selection);
        return visible.IsEmpty ? default : new((visible.X - display.X) / scaleX, (visible.Y - display.Y) / scaleY,
            visible.Width / scaleX, visible.Height / scaleY);
    }

    // A customized or migrated layout can exceed a full monitor row. Keep the
    // user's direct actions on a second line when there is room for both lines.
    // Reserve a button plus frame insets for the wrap boundary.
    public static bool FitsExpanded(double availableWidth, double expandedWidth) =>
        availableWidth >= expandedWidth || availableWidth >= 480 && expandedWidth <= 2 * (availableWidth - 64);

    public static double ToolbarLeft(double left, double right, double width, double available, bool alignLeft) =>
        Math.Clamp(alignLeft ? left : right - width, 0, Math.Max(0, available - width));

    // The viewport and every obstacle use the same monitor-local DIP coordinates.
    public static DipRect Toolbar(DipRect viewport, DipRect selection, DipRect barSize, bool alignLeft)
    {
        double below = selection.Bottom + Gap;
        double above = selection.Y - barSize.Height - Gap;
        double x = ToolbarLeft(selection.X, selection.Right, barSize.Width, viewport.Width, alignLeft);
        return Clamp(viewport, barSize with { X = x, Y = below + barSize.Height <= viewport.Height ? below : above });
    }

    public static DipRect Label(DipRect viewport, DipRect selection, DipRect labelSize, DipRect toolbar = default,
        DipRect notice = default)
    {
        double above = selection.Y - labelSize.Height - Gap;
        double below = selection.Bottom + Gap;
        DipRect label = Clamp(viewport, labelSize with { X = selection.X });

        if (Fits(above)) return At(above);
        if (Fits(below)) return At(below);

        double aboveToolbar = toolbar.Y - label.Height - Gap;
        double belowToolbar = toolbar.Bottom + Gap;
        if (!toolbar.IsEmpty)
        {
            if (Fits(aboveToolbar) && At(aboveToolbar).Bottom <= selection.Y) return At(aboveToolbar);
            if (Fits(belowToolbar) && belowToolbar >= selection.Bottom) return At(belowToolbar);
        }

        // A session notice can wrap to several lines at either edge of the display.
        ReadOnlySpan<double> fallback = [Gap, notice.Bottom + Gap, belowToolbar, aboveToolbar,
            notice.Y - label.Height - Gap, 0, viewport.Height - label.Height];
        foreach (double y in fallback)
        {
            if (Fits(y)) return At(y);
        }

        // If the gaps are the only reason nothing fits, keep the label clear of both controls.
        if (!notice.IsEmpty)
        {
            ReadOnlySpan<double> tight = [notice.Bottom, notice.Y - label.Height, toolbar.Bottom, toolbar.Y - label.Height];
            foreach (double y in tight)
                if (Fits(y)) return At(y);

            // On a short display, prefer moving sideways to hiding dimensions under a control.
            ReadOnlySpan<double> columns = [0, viewport.Width - label.Width, toolbar.Right, notice.Right];
            ReadOnlySpan<double> rows = [0, viewport.Height - label.Height, toolbar.Bottom, notice.Bottom];
            foreach (double x in columns)
            {
                if (x < 0 || x + label.Width > viewport.Width) continue;
                foreach (double y in rows)
                {
                    if (y < 0 || y + label.Height > viewport.Height) continue;
                    var candidate = label with { X = x, Y = y };
                    if (!candidate.Intersects(toolbar) && !candidate.Intersects(notice)) return candidate;
                }
            }
        }
        return Clamp(viewport, At(Gap));

        DipRect At(double y) => label with { Y = y };
        bool Fits(double y) => y >= 0 && y + label.Height <= viewport.Height &&
            !At(y).Intersects(toolbar) && !At(y).Intersects(notice);
    }

    public static double PopupMaxHeight(DipRect viewport, DipRect toolbar, DipRect label)
    {
        double above = Math.Min(toolbar.Y, label.Y) - Gap;
        double below = viewport.Height - Math.Max(toolbar.Bottom, label.Bottom) - Gap;
        double between = Math.Max(label.Y - toolbar.Bottom, toolbar.Y - label.Bottom) - 2 * Gap;
        // Leave space for an item and the menu's scroll controls on exceptionally short displays.
        return Math.Min(viewport.Height, Math.Max(72, Math.Max(above, Math.Max(between, below))));
    }

    public static DipRect Popup(DipRect viewport, DipRect popupSize, DipRect anchor, DipRect toolbar, DipRect label)
    {
        DipRect popup = Clamp(viewport, popupSize with { X = anchor.X, Y = toolbar.Bottom + Gap });
        double above = toolbar.Y - popup.Height - Gap;
        DipRect[] candidates =
        [
            popup,
            popup with { Y = above },
            popup with { X = toolbar.Right + Gap, Y = anchor.Y },
            popup with { X = toolbar.X - popup.Width - Gap, Y = anchor.Y },
            popup with { Y = label.Bottom + Gap },
            popup with { Y = label.Y - popup.Height - Gap },
            // A short viewport may only fit the minimum menu height alongside the label.
            popup with { X = label.Right + Gap },
            popup with { X = label.X - popup.Width - Gap },
            popup with { X = label.Right + Gap, Y = above },
            popup with { X = label.X - popup.Width - Gap, Y = above }
        ];
        foreach (DipRect position in candidates)
        {
            DipRect candidate = Clamp(viewport, position);
            if (!candidate.Intersects(toolbar) && !candidate.Intersects(label))
                return candidate;
        }

        return popup;
    }

    private static DipRect Clamp(DipRect viewport, DipRect rect)
    {
        double width = Math.Min(viewport.Width, rect.Width);
        double height = Math.Min(viewport.Height, rect.Height);
        return new(Math.Clamp(rect.X, 0, viewport.Width - width), Math.Clamp(rect.Y, 0, viewport.Height - height),
            width, height);
    }
}
