using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private sealed record Slot(string Id, bool Menu = false);
    internal ContextMenu PreviewMenu { get; } = new() { Placement = PlacementMode.Bottom };

    // The editor and the preview use the same fixed slots. Only the preview requests overflow.
    private IEnumerable<List<Slot>> Rows(ToolbarProjection view, bool compact = false)
    {
        var row = new List<Slot>();
        void Fixed(string id)
        {
            if (view.Fixed.Contains(id)) row.Add(new(id));
        }
        bool alpha = !toolbarLayout.SharedOrder && view.Primary.Contains("quick-save");
        void Segment(string segment) => row.AddRange(view.Primary
            .Where(id => ToolbarRegistry.Get(id).Segment == segment && !(alpha && id == "quick-save"))
            .Select(id => new Slot(id)));

        if (Surface == ToolbarSurface.Capture)
        {
            foreach (var id in view.Fixed.Where(id => id != "magnifier")) Fixed(id);
            row.AddRange(view.Primary.Take(1).Select(id => new Slot(id)));
            Fixed("magnifier");
            row.AddRange(view.Primary.Skip(1).Select(id => new Slot(id)));
        }
        else
        {
            if (Surface == ToolbarSurface.Editor)
            {
                Segment("drawing");
                Segment("edit");
                Fixed("output-options");
                yield return row;
                row = [];
            }
            Fixed("cancel");
            Fixed("tools-toggle");
            if (Surface != ToolbarSurface.Editor)
            {
                Segment("edit");
                Fixed("output-options");
            }
            Segment("common");
        }
        if (compact && (view.Rescue.Count > 0 || view.Groups.Count > 0))
            row.Add(new("rescue", true));
        else row.AddRange(view.Groups.Select(g => new Slot(g.Id, true)));
        if (Surface != ToolbarSurface.Capture)
        {
            Fixed("pin");
            if (alpha) row.Add(new("quick-save"));
            Fixed("save");
            Fixed("copy");
            Fixed("apply-to-pin");
        }
        yield return row;
        if (Surface is ToolbarSurface.Inline or ToolbarSurface.Pin)
        {
            row = [];
            Segment("drawing");
            if (row.Count != 0) yield return row;
        }
    }

    private string NameOf(string id) => id switch
    {
        "history" => Ui.Chinese ? "历史截图" : "Capture history",
        "output-options" => Ui.Chinese ? "输出样式" : "Output style",
        "cancel" when Surface == ToolbarSurface.Inline => Ui.Chinese ? "返回选区" : "Back to selection",
        "cancel" => Ui.Cancel,
        "tools-toggle" => Ui.Chinese ? "收起工具" : "Collapse tools",
        "copy" when Surface == ToolbarSurface.Inline => Ui.Chinese ? "完成并复制" : "Done and copy",
        "options" when Surface != ToolbarSurface.Editor => Ui.Chinese ? "画笔样式" : "Drawing options",
        "area-brush" when !Ui.Chinese => "Area brush",
        _ => ToolbarLabels.Command(id)
    };

    // No live command instances, capture sessions or output delegates enter the preview.
    private FrameworkElement ToolbarIcon(string id, bool menu)
    {
        if (menu) return CommandIcon.Symbol(ToolbarLabels.Glyph(id));
        if (ToolbarRegistry.Get(id).Segment == "drawing")
        {
            var path = new System.Windows.Shapes.Path
            {
                Width = 20, Height = 20, StrokeThickness = 1.65,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = ToolIcons.For(Enum.Parse<MarkTool>(ToolbarRegistry.DrawingName(id)))
            };
            path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,
                    typeof(Control), 1)
            });
            return path;
        }
        return CommandIcon.Symbol(id switch
        {
            "undo" => "\uE7A7", "redo" => "\uE7A6", "options" => "\uE713",
            "output-options" => "\uE790", "tools-toggle" => "\uE70E",
            "cancel" => Surface == ToolbarSurface.Inline ? "\uE72B" : "\uE711",
            "ocr" => "\uE8D2", "upload" => "\uE898", "scan" => "\uE8FE",
            "pin" => "\uE718", "quick-save" => "\uE896", "save" => "\uE74E",
            "copy" when Surface == ToolbarSurface.Inline => "\uE73E",
            "copy" => "\uE8C8", "apply-to-pin" => "\uE73E", "annotate" => "\uE70F",
            "scroll" => "\uE74B", "size" => "\uE740", "history" => "\uE81C",
            "magnifier" => "\uE721", _ => throw new ArgumentOutOfRangeException(nameof(id))
        });
    }

    private void PreviewToolbar()
    {
        PreviewMenu.IsOpen = false;
        PreviewMenu.Items.Clear();
        PreviewMenu.PlacementTarget = null;
        ToolbarPreview.Children.Clear();
        bool compact = ToolbarCompact.IsChecked == true;
        var view = View(compact);
        var stack = new StackPanel();
        foreach (var slots in Rows(view, compact))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (Surface is ToolbarSurface.Inline or ToolbarSurface.Pin && stack.Children.Count == 0)
                row.Children.Add(CommandIcon.Symbol("\uE759"));
            foreach (var slot in slots)
            {
                var button = PreviewButton(slot, view);
                if (Surface == ToolbarSurface.Capture && slot.Id == view.Primary.FirstOrDefault())
                    CommandIcon.StartGroup(button);
                row.Children.Add(button);
            }
            if (Surface == ToolbarSurface.Editor)
            {
                var border = new Border { Child = row, Padding = new Thickness(5), CornerRadius = new CornerRadius(9),
                    BorderThickness = new Thickness(1), Margin = new Thickness(0, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Center };
                border.SetResourceReference(Border.BackgroundProperty, "Surface");
                border.SetResourceReference(Border.BorderBrushProperty, "Outline");
                ToolbarPreview.Children.Add(border);
            }
            else if (stack.Children.Count == 0) stack.Children.Add(row);
            else
            {
                var strip = new Border { Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(3),
                    Margin = new Thickness(0, 4, 0, 0) };
                strip.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
                stack.Children.Add(strip);
            }
        }
        if (stack.Children.Count > 0) ToolbarPreview.Children.Add(OverlayWindow.ToolbarFrame(stack));
    }

    private bool IsInitialTool(string id) => StartTool.SelectedIndex >= 0 &&
        ToolbarRegistry.Get(id).Segment == "drawing" && ToolbarRegistry.DrawingName(id) == InitialTools[StartTool.SelectedIndex];

    private Button PreviewButton(Slot slot, ToolbarProjection view)
    {
        string id = slot.Id;
        string name = slot.Menu ? ToolbarLabels.Group(id) : NameOf(id);
        var button = new Button { Width = 34, Height = 34, Padding = new Thickness(0), Margin = new Thickness(1),
            BorderThickness = new Thickness(0), Content = ToolbarIcon(id, slot.Menu) };
        CommandIcon.DescribeAction(button, name);
        AutomationProperties.SetAutomationId(button, (slot.Menu ? "PreviewMenu-" : "PreviewAction-") + id);
        if (Surface != ToolbarSurface.Capture)
        {
            if (id is "pin" or "ocr" || Surface != ToolbarSurface.Editor && id is "undo" or "options" ||
                Surface == ToolbarSurface.Pin && id == "quick-save") CommandIcon.StartGroup(button);
            if (id == "apply-to-pin" || id == "copy" && Surface != ToolbarSurface.Pin)
                CommandIcon.MakePrimary(button);
            if (!slot.Menu && ToolbarRegistry.Get(id).Segment == "drawing")
            {
                button.Width = 36;
                if (Surface != ToolbarSurface.Editor && id is "pencil" or "text" or "redact" or "select")
                    button.Margin = new Thickness(6, 1, 1, 1);
                if (IsInitialTool(id))
                    button.SetResourceReference(Control.BackgroundProperty, "Selected");
            }
        }
        if (slot.Menu && Surface != ToolbarSurface.Capture && StartTool.SelectedIndex >= 0 &&
            view.Groups.Where(group => id == "rescue" || id == group.Id).SelectMany(group => group.Children)
                .Any(IsInitialTool))
            button.SetResourceReference(Control.BackgroundProperty, "Selected");
        button.Click += (_, _) =>
        {
            if (!slot.Menu) SelectEntry(new(id, Tier.Primary));
            else if (id != "rescue") SelectEntry(new(id, Tier.Group));
            if (slot.Menu || id == "magnifier") OpenPreviewMenu(button, id, view);
        };
        return button;
    }

    private void OpenPreviewMenu(Button anchor, string id, ToolbarProjection view)
    {
        PreviewMenu.Items.Clear();
        PreviewMenu.PlacementTarget = anchor;
        AutomationProperties.SetName(PreviewMenu, AutomationProperties.GetName(anchor));
        if (id == "magnifier")
        {
            // Copy the visible choices, without binding to the live loupe or any settings setter.
            var sample = ReadLoupe();
            MenuItem Section(string title)
            {
                var section = new MenuItem { Header = title };
                PreviewMenu.Items.Add(section);
                return section;
            }
            var zoom = Section($"{Ui.LoupeSize} · {sample.Scale}×");
            foreach (int scale in new[] { 4, 7, 9, 12, 13, 18, sample.Scale }.Distinct().Order())
                zoom.Items.Add(new MenuItem { Header = $"{scale}×", IsChecked = scale == sample.Scale });
            var grid = Section(Ui.LoupeGrid);
            foreach (int size in new[] { 5, 9, 15 })
                grid.Items.Add(new MenuItem { Header = $"{size} × {size}", IsChecked = size == sample.GridSize });
            grid.Items.Add(new Separator());
            grid.Items.Add(new MenuItem { Header = Ui.LoupeGuides, IsChecked = sample.GridLines });
            var marker = Section(Ui.LoupeMarker);
            foreach (var (key, label) in new[] { ("outline", Ui.LoupeOutline), ("crosshair", Ui.LoupeCrosshair), ("hidden", Ui.LoupeHidden) })
                marker.Items.Add(new MenuItem { Header = label, IsChecked = sample.Marker == key });
        }
        else
        {
            void Add(string key)
            {
                var item = new MenuItem { Header = ToolbarIcon(key, false), MinHeight = 30, IsChecked = IsInitialTool(key) };
                string name = NameOf(key);
                if (id == "rescue") name = $"{ToolbarLabels.Group(ToolbarRegistry.Get(key).Group)} · {name}";
                CommandIcon.DescribeAction(item, name);
                AutomationProperties.SetAutomationId(item, "PreviewItem-" + key);
                item.Click += (_, _) => SelectEntry(new(key, View().Primary.Contains(key) ? Tier.Primary : Tier.Child));
                PreviewMenu.Items.Add(item);
            }
            foreach (string key in view.Rescue) Add(key);
            foreach (var group in view.Groups.Where(g => id == "rescue" || g.Id == id))
            {
                if (PreviewMenu.Items.Count > 0) PreviewMenu.Items.Add(new Separator());
                foreach (var key in group.Children) Add(key);
            }
        }
        anchor.Focus();
        PreviewMenu.IsOpen = true;
    }
}
