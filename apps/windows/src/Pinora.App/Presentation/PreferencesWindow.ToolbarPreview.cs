using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    internal ContextMenu PreviewMenu { get; } = new() { Placement = PlacementMode.Bottom };

    private string NameOf(string id) => id switch
    {
        "history" => Ui.Chinese ? "历史截图" : "Capture history",
        "output-options" => Ui.Chinese ? "输出样式" : "Output style",
        "cancel" when Surface == ToolbarSurface.Inline => Ui.Chinese ? "返回选区" : "Back to selection",
        "cancel" => Ui.Cancel,
        "tools-toggle" => Ui.Chinese ? "收起工具详情" : "Collapse tool details",
        "copy" when Surface == ToolbarSurface.Inline => Ui.Chinese ? "完成并复制" : "Done and copy",
        "options" when Surface != ToolbarSurface.Editor => Ui.Chinese ? "画笔样式" : "Drawing options",
        "area-brush" when !Ui.Chinese => "Area brush",
        _ => ToolbarLabels.Command(id)
    };

    // No live command instances, capture sessions or output delegates enter the preview.
    private FrameworkElement ToolbarIcon(string id, bool menu)
    {
        if (menu) return CommandIcon.MenuSymbol(ToolbarLabels.Glyph(id));
        if (ToolbarRegistry.Get(id).IsDrawing) return CommandIcon.DrawingSymbol(id);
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
        var view = View(ToolbarCompact.IsChecked == true);
        if (Surface is ToolbarSurface.Inline or ToolbarSurface.Pin)
            ToolbarPreview.Children.Add(CommandIcon.Symbol("\uE759"));
        foreach (string id in view.Row)
            ToolbarPreview.Children.Add(PreviewButton(id, view));
        MarkPreview(view.Groups.FirstOrDefault(g => g.Children.Contains(selected))?.Id ?? selected, IsFixed(selected));
    }

    private void MarkPreview(string id, bool locked)
    {
        if (ToolbarCompact.IsChecked == true && !locked) id = "rescue";
        foreach (var button in ToolbarPreview.Children.OfType<Button>())
        {
            bool active = Equals(button.Tag, id);
            AutomationProperties.SetItemStatus(button, active ? (Ui.Chinese ? "已选中" : "Selected") : "");
            button.BorderThickness = new Thickness(active ? 2 : 0);
            if (!active)
            {
                button.ClearValue(Control.BorderBrushProperty);
                continue;
            }
            button.SetResourceReference(Control.BorderBrushProperty, "Emphasis");
            // Reveal only the corresponding horizontal slot, leaving the settings page in place.
            if (ToolbarPreviewScroll.IsVisible) Dispatcher.InvokeAsync(() =>
            {
                if (!button.IsVisible || button.BorderThickness.Left == 0) return;
                double left = button.TranslatePoint(new Point(), ToolbarPreviewScroll).X;
                double right = left + button.ActualWidth - ToolbarPreviewScroll.ViewportWidth;
                if (left < 0 || right > 0)
                    ToolbarPreviewScroll.ScrollToHorizontalOffset(ToolbarPreviewScroll.HorizontalOffset + (left < 0 ? left : right));
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private bool IsInitialTool(string id) => StartTool.SelectedIndex >= 0 &&
        ToolbarRegistry.Get(id).IsDrawing && ToolbarRegistry.DrawingName(id) == InitialTools[StartTool.SelectedIndex];

    private Button PreviewButton(string id, ToolbarProjection view)
    {
        bool menu = id == "rescue" || IsMenu(id);
        string name = id == "rescue" ? Ui.CaptureMoreActions : menu ? ToolbarLabels.Group(id) : NameOf(id);
        var button = new Button { Width = 34, Height = 34, Padding = new Thickness(0), Margin = new Thickness(1),
            Tag = id, Content = ToolbarIcon(id, menu) };
        CommandIcon.DescribeAction(button, name);
        AutomationProperties.SetAutomationId(button, (menu ? "PreviewMenu-" : "PreviewAction-") + id);
        if (Surface != ToolbarSurface.Capture)
        {
            if (id == "apply-to-pin" || id == "copy" && Surface != ToolbarSurface.Pin)
                CommandIcon.MakePrimary(button);
            bool initial = menu
                ? view.Groups.Where(g => id == "rescue" || id == g.Id).SelectMany(g => g.Children).Any(IsInitialTool)
                : IsInitialTool(id);
            if (initial) button.SetResourceReference(Control.BackgroundProperty, "Selected");
        }
        button.Click += (_, _) =>
        {
            if (id != "rescue") SelectEntry(id, focus: !menu && id != "magnifier");
            if (menu || id == "magnifier") OpenPreviewMenu(button, id, view);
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
            foreach (var group in view.Groups.Where(g => id == "rescue" || g.Id == id))
            {
                string prefix = id == "rescue" ? ToolbarLabels.Group(group.Id) + " · " : "";
                foreach (string key in group.Children)
                {
                    string name = ToolbarLabels.Command(key);
                    var item = new MenuItem { Header = name, Icon = ToolbarIcon(key, false),
                        MinHeight = 32, IsChecked = Surface != ToolbarSurface.Capture && IsInitialTool(key) };
                    CommandIcon.DescribeAction(item, prefix + name);
                    AutomationProperties.SetAutomationId(item, "PreviewItem-" + key);
                    item.Click += (_, _) =>
                    {
                        PreviewMenu.IsOpen = false;
                        SelectEntry(key, focus: true);
                    };
                    PreviewMenu.Items.Add(item);
                }
            }
        }
        anchor.Focus();
        PreviewMenu.IsOpen = true;
    }
}
