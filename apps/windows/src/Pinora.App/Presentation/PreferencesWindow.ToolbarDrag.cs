using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    // Keep the gesture local to the draft. No shell drag data or external drop targets.
    private void EnableToolbarDrag(ListBoxItem source)
    {
        Point origin = default;
        ListBoxItem? target = null;
        DispatcherTimer? scroll = null;
        source.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!source.CaptureMouse()) return;
            e.Handled = true;
            origin = e.GetPosition(this);
            source.IsSelected = true;
            source.Focus();
        };
        source.PreviewMouseMove += (_, e) =>
        {
            if (!source.IsMouseCaptured) return;
            Point point = e.GetPosition(this);
            if (scroll == null && Math.Abs(point.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(point.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            // The pointer can stay still while the page moves under it.
            if (scroll == null)
            {
                scroll = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, ScrollAtEdge, Dispatcher);
                PageScroll.ScrollChanged += PageScrolled;
            }
            UpdateTarget(point);
        };

        void ScrollAtEdge(object? sender, EventArgs e)
        {
            var point = Mouse.GetPosition(PageScroll);
            double offset = ToolbarDragOffset(point, PageScroll.ViewportWidth, PageScroll.ViewportHeight);
            if (offset != 0) PageScroll.ScrollToVerticalOffset(PageScroll.VerticalOffset + offset);
        }

        void PageScrolled(object sender, ScrollChangedEventArgs e) => UpdateTarget(Mouse.GetPosition(this));

        void UpdateTarget(Point point)
        {
            var hit = InputHitTest(point) as DependencyObject;
            var item = hit == null ? null : (ItemsControl.ContainerFromElement(ToolbarOrder, hit)
                ?? ItemsControl.ContainerFromElement(ToolbarChildren, hit)) as ListBoxItem;
            ClearTarget();
            if (item == null || item == source || !Equals(source.Tag, selected)) return;
            var placement = DropPlacement((string)item.Tag, TranslatePoint(point, item).X / item.ActualWidth);
            if (placement == Placement.None) return;
            item.BorderThickness = placement switch
            {
                Placement.Into => new Thickness(3),
                Placement.Before => new Thickness(3, 0, 0, 0),
                _ => new Thickness(0, 0, 3, 0)
            };
            target = item;
        }

        source.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!source.IsMouseCaptured) return;
            e.Handled = true;
            var to = target;
            source.ReleaseMouseCapture();
            if (to != null && Equals(source.Tag, selected))
            {
                var point = e.GetPosition(to);
                if (new Rect(to.RenderSize).Contains(point)) DropEntry((string)to.Tag, point.X / to.ActualWidth);
            }
        };
        source.PreviewKeyDown += (_, e) =>
        {
            if (!source.IsMouseCaptured || e.Key != Key.Escape) return;
            e.Handled = true;
            source.ReleaseMouseCapture();
        };
        source.LostMouseCapture += (_, _) =>
        {
            scroll?.Stop();
            scroll = null;
            PageScroll.ScrollChanged -= PageScrolled;
            ClearTarget();
        };

        void ClearTarget()
        {
            target?.ClearValue(Control.BorderThicknessProperty);
            target = null;
        }
    }

    internal static double ToolbarDragOffset(Point point, double width, double height)
    {
        if (point.X < 0 || point.X > width || point.Y < 0 || point.Y > height) return 0;
        double edge = Math.Min(24, height / 4);
        return point.Y < edge ? -12 : point.Y > height - edge ? 12 : 0;
    }

    private enum Placement { None, Before, After, Into }

    // A menu's center accepts a command. Its edges remain available for inserting beside it.
    private Placement DropPlacement(string target, double fraction)
    {
        if (target == selected || IsFixed(target) || IsFixed(selected)) return Placement.None;
        if (!IsMenu(selected) && IsMenu(target) && fraction is >= .2 and <= .8)
            return ToolbarChildren.SelectedItem != null && toolbarLayout.GroupOf(selected) == target
                ? Placement.None : Placement.Into;
        if (!peers.Contains(target) && !(ToolbarChildren.SelectedItem != null && View().Row.Contains(target)))
            return Placement.None;
        return fraction < .5 ? Placement.Before : Placement.After;
    }

    internal void DropEntry(string target, double fraction)
    {
        var placement = DropPlacement(target, fraction);
        if (placement == Placement.None) return;
        if (placement == Placement.Into)
        {
            PlaceEntry(target);
            return;
        }

        var order = peers;
        bool promote = !order.Contains(target);
        if (promote) order = View().Row.Where(id => !IsFixed(id)).ToArray();
        int insert = Array.IndexOf(order, target) + (placement == Placement.After ? 1 : 0);
        if (promote)
        {
            toolbarLayout = toolbarLayout.Place(selected, null);
            var row = View().Row;
            // Promoting the last child may also remove the original menu from the row.
            insert = order.Take(insert).Count(row.Contains);
            order = row.Where(id => !IsFixed(id)).ToArray();
        }
        int index = Array.IndexOf(order, selected);
        if (index < insert) insert--;
        int direction = Math.Sign(insert - index);
        for (; index != insert; index += direction)
            toolbarLayout = toolbarLayout.Swap(selected, order[index + direction]);
        RefreshToolbar(focus: true);
    }
}
