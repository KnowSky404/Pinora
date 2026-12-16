using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pinora.Core;

namespace Pinora.App.Presentation;

// The same command instances move between rows, preserving handlers and enabled states.
internal sealed class ToolbarGroups
{
    private readonly WrapPanel row = new() { HorizontalAlignment = HorizontalAlignment.Center };
    internal Border Panel { get; }
    private readonly Dictionary<string, (Button Toggle, List<Button> Items)> groups = new();
    private Button? active;
    internal bool Expanded => active != null;

    internal ToolbarGroups()
    {
        Panel = new Border { Child = row, Visibility = Visibility.Collapsed, Margin = new Thickness(0,4,0,0),
            Padding = new Thickness(3), CornerRadius = new CornerRadius(9) };
        Panel.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
    }

    internal static Button DrawingButton(MarkTool tool)
    {
        var button = new Button { Width = 34, Height = 34, Margin = new Thickness(1),
            Padding = new Thickness(0), BorderThickness = new Thickness(0), Tag = tool };
        var path = new System.Windows.Shapes.Path { Width = 20, Height = 20, Data = ToolIcons.For(tool),
            StrokeThickness = 1.65, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round };
        path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = button });
        button.Content = path;
        CommandIcon.Describe(button, Ui.Choice(tool.ToString()));
        return button;
    }

    internal static string Group(string id) => id switch
    {
        "Ocr" or "Scan" => "Read",
        "Save" or "QuickSave" or "Upload" or "Export" => "File",
        "Scroll" or "Loupe" or "History" or "Size" => "Region",
        "Edit" or "Style" or "Undo" or "Redo" => "Edit",
        _ => "More"
    };

    internal static string Label(string group) => group switch
    {
        "Read" => Ui.Chinese ? "识别 · 文字 / 扫码" : "Recognize text or codes",
        "File" => Ui.Chinese ? "保存与分享" : "Save and share",
        "Region" => Ui.Chinese ? "选区工具" : "Region tools",
        "Edit" => Ui.Chinese ? "标注工具" : "Annotation tools",
        "Draw" => Ui.Chinese ? "绘图工具" : "Drawing tools",
        _ => Ui.Chinese ? "更多操作" : "More actions"
    };

    internal void Arrange(WrapPanel primary, string? overrides, params (string Id, Button Button)[] entries)
    {
        foreach (var (id, button) in entries)
        {
            if (ToolbarLayout.Primary(id, overrides) || button.Visibility == Visibility.Collapsed) continue;
            string group = Group(id);
            int index = primary.Children.IndexOf(button);
            primary.Children.Remove(button);
            if (!groups.TryGetValue(group, out var menu))
            {
                var toggle = new Button { Tag = group };
                string icon = group switch
                {
                    "Read" => "\uE8FE", "File" => "\uE8B7", "Region" => "\uE740",
                    "Edit" => "\uE70F", _ => "\uE712"
                };
                CommandIcon.Apply(toggle, icon, Label(group));
                menu = (toggle, []);
                groups.Add(group, menu);
                primary.Children.Insert(index, toggle);
                toggle.Click += (_, _) => Toggle(group);
            }
            menu.Items.Add(button);
            if (id != "Done") button.Margin = new Thickness(1);
            button.Click += (_, _) => Close();
        }
        foreach (var (name, menu) in groups)
            CommandIcon.Describe(menu.Toggle, Label(name) + "\n" + string.Join(" · ", menu.Items.Select(b => b.ToolTip)));
    }

    private void Toggle(string group)
    {
        var menu = groups[group];
        bool close = active == menu.Toggle;
        Close();
        if (close) return;
        active = menu.Toggle;
        active.SetResourceReference(Control.BackgroundProperty, "Selected");
        foreach (var button in menu.Items) row.Children.Add(button);
        Panel.Visibility = Visibility.Visible;
    }

    internal void Close()
    {
        active?.ClearValue(Control.BackgroundProperty);
        active = null;
        row.Children.Clear();
        Panel.Visibility = Visibility.Collapsed;
    }
}

public partial class PreferencesWindow
{
    private readonly Dictionary<string, CheckBox> toolbarChecks = new();
    private void InitializeToolbar(CapturePreferences prefs)
    {
        ToolbarPage.Content = Ui.Chinese ? "操作栏" : "Toolbar";
        ToolbarSettings.Children.Add(new TextBlock { Margin = new Thickness(0,10,0,4), TextWrapping = TextWrapping.Wrap,
            Text = Ui.Chinese ? "勾选放在一级操作栏，取消勾选放进对应的二级菜单。截图和贴图标注共用布局。"
                : "Checked commands appear on the first row. Unchecked commands appear in their group. Capture and pin editing share the layout." });
        var reset = new Button { HorizontalAlignment = HorizontalAlignment.Left,
            Content = Ui.Chinese ? "恢复默认布局" : "Reset toolbar" };
        reset.Click += (_, _) =>
        {
            foreach (var (id, check) in toolbarChecks) check.IsChecked = ToolbarLayout.DefaultPrimary(id);
        };
        ToolbarSettings.Children.Add(reset);
        (string Id, string Zh, string En)[] commands =
        [
            ("Done","完成","Done"), ("Back","返回 / 取消","Back / Cancel"), ("Copy","复制","Copy"), ("Pin","贴图","Pin"),
            ("Edit","标注","Annotate"), ("Undo","撤销","Undo"), ("Redo","重做","Redo"), ("Style","画笔样式","Drawing style"),
            ("Ocr","文字识别","OCR"), ("Scan","扫码","Scan codes"),
            ("Save","另存为","Save as"), ("QuickSave","快速保存","Quick save"), ("Upload","上传","Upload"), ("Export","导出样式","Export style"),
            ("Scroll","滚动截图","Scrolling capture"), ("Size","精确尺寸","Dimensions"), ("Loupe","放大镜","Loupe"), ("History","回放历史","Replay history")
        ];
        foreach (var group in commands.GroupBy(item => ToolbarGroups.Group(item.Id)))
        {
            var section = Section(group.Key);
            foreach (var (id, zh, en) in group) Add(section, id, Ui.Chinese ? zh : en);
        }
        var drawing = Section("Draw");
        foreach (var tool in Enum.GetValues<MarkTool>()) Add(drawing, tool.ToString(), Ui.Choice(tool.ToString()));

        WrapPanel Section(string key)
        {
            ToolbarSettings.Children.Add(new TextBlock { Text = ToolbarGroups.Label(key), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0,12,0,5) });
            var section = new WrapPanel();
            ToolbarSettings.Children.Add(section);
            return section;
        }
        void Add(WrapPanel section, string id, string label)
        {
            var check = new CheckBox { Content = label, MinWidth = 122, Margin = new Thickness(0,5,12,5),
                IsChecked = ToolbarLayout.Primary(id, prefs.ToolbarOverrides), Tag = id };
            toolbarChecks.Add(id, check);
            section.Children.Add(check);
        }
    }

    private string? ReadToolbar()
    {
        string value = string.Join(",", toolbarChecks.Where(entry =>
            entry.Value.IsChecked != ToolbarLayout.DefaultPrimary(entry.Key)).Select(entry => entry.Key));
        return value.Length == 0 ? null : value;
    }
}
