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

    private static string NameOf(string id) => id switch
    {
        "history" => Ui.Chinese ? "历史截图" : "Capture history",
        "output-options" => Ui.Chinese ? "输出样式" : "Output style",
        "area-brush" when !Ui.Chinese => "Area brush",
        _ => ToolbarLabels.Command(id)
    };

    // No live command instances, capture sessions or output delegates enter the preview.
    private static FrameworkElement ToolbarIcon(string id, bool menu)
    {
        if (menu) return CommandIcon.MenuSymbol(ToolbarLabels.Glyph(id));
        if (ToolbarRegistry.Get(id).IsDrawing) return CommandIcon.DrawingSymbol(id);
        return CommandIcon.Symbol(id switch
        {
            "undo" => "\uE7A7", "redo" => "\uE7A6", "options" => "\uE713",
            "output-options" => "\uE790", "tools-toggle" => "\uE70E",
            "cancel" => "\uE711",
            "ocr" => "\uE8D2", "upload" => "\uE898", "scan" => "\uE8FE",
            "pin" => "\uE718", "quick-save" => "\uE896", "save" => "\uE74E",
            "copy" => "\uE8C8", "annotate" => "\uE70F",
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
        var view = toolbarLayout.Project(compact: ToolbarCompact.IsChecked == true);
        ToolbarPinHint.Visibility = view.Row.Contains("pin") || view.Groups.Any(g => g.Children.Contains("pin"))
            ? Visibility.Collapsed : Visibility.Visible;
        foreach (string id in view.Row)
            ToolbarPreview.Children.Add(PreviewButton(id, view));
        ToolbarPreview.GroupCommands(view.Row);
        MarkPreview();
    }

    private string? CompactPreviewTarget() => IsMenu(selected)
        ? toolbarLayout.Project().Groups.FirstOrDefault(group => group.Id == selected)?.Children.FirstOrDefault()
        : selected;

    private void MarkPreview()
    {
        // Resolve against the actual full row first. The compact menu also holds
        // direct commands, which must never stand in for a hidden menu or item.
        var full = toolbarLayout.Project();
        string? id = full.Row.Contains(selected) ? selected
            : full.Groups.FirstOrDefault(g => g.Children.Contains(selected))?.Id;
        if (id != null && ToolbarCompact.IsChecked == true && !IsFixed(id)) id = "rescue";
        if (id == "rescue")
        {
            string label = NameOf(CompactPreviewTarget() ?? selected);
            ToolbarHint.Text = Ui.Chinese
                ? $"窄屏下，点击「{Ui.CaptureMoreActions}」查找「{label}」。预览只定位，不执行命令。"
                : $"Find {label} in “{Ui.CaptureMoreActions}” on narrow screens. Preview clicks only locate commands.";
        }
        else
            ToolbarHint.Text = Ui.Chinese ? "全局布局 · 点击预览可定位操作，不会执行命令。"
                : "Global layout · Select an icon to find it without running the command.";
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
        bool initial = menu
            ? view.Groups.Where(g => id == "rescue" || id == g.Id).SelectMany(g => g.Children).Any(IsInitialTool)
            : IsInitialTool(id);
        if (initial) button.SetResourceReference(Control.BackgroundProperty, "ToolbarSelected");
        if (id == "copy") CommandIcon.MakePrimary(button);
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
            string? target = id == "rescue" ? CompactPreviewTarget() : null;
            foreach (var group in view.Groups.Where(g => id == "rescue" || g.Id == id))
            {
                string prefix = id == "rescue" ? ToolbarLabels.Group(group.Id) + " · " : "";
                foreach (string key in group.Children)
                {
                    string name = ToolbarLabels.Command(key);
                    var item = new MenuItem { Header = name, Icon = ToolbarIcon(key, false), Tag = key,
                        MinHeight = 32, IsChecked = IsInitialTool(key) };
                    if (id == "rescue" && key == target)
                    {
                        item.FontWeight = FontWeights.SemiBold;
                        AutomationProperties.SetItemStatus(item, Ui.Chinese ? "已选中" : "Selected");
                    }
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
