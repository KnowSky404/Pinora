using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Pinora.Core;

namespace Pinora.App.Presentation;

public sealed class ToolbarStrip : WrapPanel
{
    public ToolbarStrip()
    {
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Pinora;component/Presentation/ToolbarStyles.xaml", UriKind.Relative)
        });
    }

    // Derive visual sections from the actual projection, leaving user order, tab
    // stops and wrap units intact. No separator can land alone on another row.
    internal void GroupCommands(IEnumerable<string> row)
    {
        int previous = -1;
        foreach (var (item, id) in Children.OfType<ButtonBase>().Where(b => b.Visibility == Visibility.Visible)
                     .Zip(row))
        {
            int section = id switch
            {
                "cancel" or "tools-toggle" => 0,
                "undo" or "redo" => 1,
                "copy" => 4,
                "drawing" or "edit" => 2,
                _ => !ToolbarRegistry.Groups.Contains(id) && id != "rescue" && ToolbarRegistry.Get(id).IsDrawing ? 2 : 3
            };
            item.Margin = new Thickness(previous >= 0 && previous != section ? 9 : 1, 1, 1, 1);
            previous = section;
        }
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (TryFindResource("ToolbarRule") is not Brush rule) return;
        double pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var button in Children.OfType<ButtonBase>())
        {
            if (button.Visibility != Visibility.Visible || button.Margin.Left < 9) continue;
            var offset = VisualTreeHelper.GetOffset(button);
            if (offset.X <= button.Margin.Left + 1) continue;
            context.DrawRectangle(rule, null, new Rect(offset.X - 5, offset.Y + 8, pixel, 18));
        }
    }
}
