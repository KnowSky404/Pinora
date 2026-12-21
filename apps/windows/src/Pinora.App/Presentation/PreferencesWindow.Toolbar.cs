using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private static readonly ToolbarSurface[] Contexts =
        [ToolbarSurface.Capture, ToolbarSurface.Inline, ToolbarSurface.Pin, ToolbarSurface.Editor];

    private static string SurfaceName(ToolbarSurface surface) => surface switch
    {
        ToolbarSurface.Capture => Ui.Capture,
        ToolbarSurface.Inline => Ui.Chinese ? "截图标注" : "Inline annotation",
        ToolbarSurface.Pin => Ui.Chinese ? "贴图编辑" : "Pin editing",
        _ => Ui.Chinese ? "独立编辑器" : "Editor"
    };

    private static string PrimaryLabel => Ui.Chinese ? "一级" : "Primary";
    private static string SecondaryLabel => Ui.Chinese ? "二级" : "Secondary";

    private void InitializeToolbar()
    {
        ToolbarPage.Content = Ui.Chinese ? "操作栏" : "Toolbar";
        ToolbarLayoutChoice.Content = Ui.Chinese ? "自定义操作栏" : "Customize toolbar";
        ToolbarLayoutChoice.Click += (_, _) =>
        {
            ToolbarPage.IsSelected = true;
            ToolbarPage.BringIntoView();
            ToolbarPage.Focus();
        };
        ToolbarOrderLabel.Content = Ui.Chinese ? "一级操作与二级菜单" : "Primary actions and secondary menus";
        ToolbarHint.Text = Ui.Chinese
            ? "选择操作或菜单，在同一区段内排序。带 * 的固定按钮仅在预览中显示，确保可随时退出或完成操作。"
            : "Select an action or menu to reorder it within its section. Fixed controls (*) appear only in the preview to keep exit and output available.";
        ToolbarUp.Content = Ui.Chinese ? "上移" : "Move up";
        ToolbarDown.Content = Ui.Chinese ? "下移" : "Move down";
        ToolbarReset.Content = Ui.Chinese ? "重置操作栏" : "Reset toolbar";
        ToolbarPreviewLabel.Content = Ui.Chinese ? "预览（仅展示）" : "Preview (read-only)";
        ToolbarContext.ItemsSource = Contexts.Select(SurfaceName).ToArray();
        ToolbarContext.SelectedIndex = 0;
        ToolbarCompact.Content = Ui.Chinese ? "紧凑模式" : "Compact";
        ToolbarHistory.Content = Ui.Chinese ? "有历史记录" : "History available";
        ToolbarContext.SelectionChanged += (_, _) => PreviewToolbar();
        ToolbarCompact.Click += (_, _) => PreviewToolbar();
        ToolbarHistory.Click += (_, _) => PreviewToolbar();
        LoupeMode.SelectionChanged += (_, _) => PreviewToolbar();
        ToolbarOrder.SelectionChanged += (_, _) => UpdateToolbarButtons();
        ToolbarUp.Click += (_, _) => RefreshToolbar(Moved(-1));
        ToolbarDown.Click += (_, _) => RefreshToolbar(Moved(1));
        ToolbarLevel.Click += (_, _) => RefreshToolbar(toolbarLayout.Toggle(SelectedRow.Id));
        ToolbarReset.Click += (_, _) => RefreshToolbar(ToolbarLayout.Default);
        RefreshToolbar(toolbarLayout);
    }

    private sealed record ToolbarRow(string Id, bool Group, bool Primary);
    private ToolbarRow SelectedRow => (ToolbarRow)((ListBoxItem)ToolbarOrder.SelectedItem).Tag;

    private ToolbarLayout Moved(int delta) => SelectedRow.Group
        ? toolbarLayout.MoveGroup(SelectedRow.Id, delta)
        : toolbarLayout.Move(SelectedRow.Id, delta);

    private void UpdateToolbarButtons()
    {
        if (ToolbarOrder.SelectedItem == null) return;
        ToolbarUp.IsEnabled = Moved(-1) != toolbarLayout;
        ToolbarDown.IsEnabled = Moved(1) != toolbarLayout;
        ToolbarLevel.IsEnabled = !SelectedRow.Group;
        ToolbarLevel.Content = SelectedRow.Primary
            ? (Ui.Chinese ? "移至二级" : "Move to secondary")
            : (Ui.Chinese ? "移至一级" : "Move to primary");
    }

    private void RefreshToolbar(ToolbarLayout draft)
    {
        var previous = ToolbarOrder.SelectedItem == null ? null : SelectedRow;
        int selected = 0;
        bool moving = ToolbarUp.IsKeyboardFocused || ToolbarDown.IsKeyboardFocused || ToolbarLevel.IsKeyboardFocused;
        toolbarLayout = draft;
        ToolbarOrder.Items.Clear();

        void Add(ToolbarRow row, string text)
        {
            var item = new ListBoxItem
            {
                Tag = row,
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                FontWeight = row.Group ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(row.Primary || row.Group ? 6 : 22, 4, 6, 4)
            };
            AutomationProperties.SetName(item, text);
            AutomationProperties.SetAutomationId(item, (row.Group ? "ToolbarMenu-" : "ToolbarItem-") + row.Id);
            if (previous?.Id == row.Id && previous.Group == row.Group) selected = ToolbarOrder.Items.Count;
            ToolbarOrder.Items.Add(item);
        }

        void AddCommand(string id, bool primary)
        {
            var command = ToolbarRegistry.Get(id);
            string section = command.Segment == "common" ? (Ui.Chinese ? "常用" : "Common")
                : ToolbarLabels.Group(command.Segment);
            string contexts = string.Join(" / ", Contexts.Where(command.Supports).Select(SurfaceName));
            string prefix = primary ? $"{PrimaryLabel} · {section}" : ToolbarLabels.Group(command.Group);
            Add(new(id, false, primary), $"{prefix} · {ToolbarLabels.Command(id)}\n{contexts}");
        }

        foreach (string id in draft.Primary.Split(',', StringSplitOptions.RemoveEmptyEntries))
            AddCommand(id, true);
        var children = draft.Secondary.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .ToLookup(id => ToolbarRegistry.Get(id).Group);
        foreach (string group in draft.Groups.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            Add(new(group, true, false), $"{SecondaryLabel} · {ToolbarLabels.Group(group)} ({children[group].Count()})");
            foreach (string id in children[group]) AddCommand(id, false);
        }

        ToolbarOrder.SelectedIndex = selected;
        var target = (ListBoxItem)ToolbarOrder.Items[selected];
        ToolbarOrder.ScrollIntoView(target);
        if (moving && !(ToolbarUp.IsKeyboardFocused || ToolbarDown.IsKeyboardFocused || ToolbarLevel.IsKeyboardFocused))
            target.Focus();
        PreviewToolbar();
    }

    // Text only. No command handlers or capture windows participate in the preview.
    private void PreviewToolbar()
    {
        if (ToolbarContext.SelectedIndex < 0) return;
        var surface = Contexts[ToolbarContext.SelectedIndex];
        bool compact = ToolbarCompact.IsChecked == true;
        ToolbarHistory.Visibility = surface == ToolbarSurface.Capture ? Visibility.Visible : Visibility.Collapsed;
        var view = toolbarLayout.Project(surface, compact, ToolbarHistory.IsChecked == true, LoupeMode.SelectedIndex != 2);
        var lines = new List<string>();
        var row = new List<string>();

        void Fixed(string id)
        {
            if (view.Fixed.Contains(id)) row.Add(ToolbarLabels.Command(id) + "*");
        }

        bool legacyQuickSave = !toolbarLayout.SharedOrder && view.Primary.Contains("quick-save");
        void Segment(string segment) => row.AddRange(view.Primary
            .Where(id => ToolbarRegistry.Get(id).Segment == segment && !(legacyQuickSave && id == "quick-save"))
            .Select(ToolbarLabels.Command));

        void EndRow(string title)
        {
            if (row.Count != 0) lines.Add(title + " · " + string.Join("  |  ", row));
            row.Clear();
        }

        if (surface == ToolbarSurface.Capture)
        {
            foreach (string id in view.Fixed.Where(id => id != "magnifier")) Fixed(id);
            row.AddRange(view.Primary.Take(1).Select(ToolbarLabels.Command));
            Fixed("magnifier");
            row.AddRange(view.Primary.Skip(1).Select(ToolbarLabels.Command));
        }
        else
        {
            if (surface == ToolbarSurface.Editor)
            {
                Segment("drawing");
                Segment("edit");
                Fixed("output-options");
                EndRow(ToolbarLabels.Group("drawing"));
            }
            Fixed("cancel");
            Fixed("tools-toggle");
            if (surface != ToolbarSurface.Editor)
            {
                Segment("edit");
                Fixed("output-options");
            }
            Segment("common");
        }

        string rescue = Ui.Chinese ? "更多操作" : "More actions";
        if (compact && (view.Rescue.Count > 0 || view.Groups.Count > 0)) row.Add(rescue + " ▾");
        else row.AddRange(view.Groups.Select(group => ToolbarLabels.Group(group.Id) + " ▾"));
        if (surface != ToolbarSurface.Capture)
        {
            Fixed("pin");
            if (legacyQuickSave) row.Add(ToolbarLabels.Command("quick-save"));
            Fixed("save");
            Fixed("copy");
            Fixed("apply-to-pin");
        }
        EndRow(PrimaryLabel);
        if (surface is ToolbarSurface.Inline or ToolbarSurface.Pin)
        {
            Segment("drawing");
            EndRow(ToolbarLabels.Group("drawing"));
        }
        foreach (var id in view.Rescue)
            lines.Add($"{ToolbarLabels.Group(ToolbarRegistry.Get(id).Group)} · {ToolbarLabels.Command(id)}");
        foreach (var group in view.Groups)
            lines.Add(ToolbarLabels.Group(group.Id) + " · " + string.Join("  |  ", group.Children.Select(ToolbarLabels.Command)));
        ToolbarPreview.Text = string.Join("\n", lines);
    }
}
