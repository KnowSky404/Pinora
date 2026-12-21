using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private static readonly ToolbarSurface[] Contexts =
        [ToolbarSurface.Capture, ToolbarSurface.Inline, ToolbarSurface.Pin, ToolbarSurface.Editor];
    private ToolbarSurface Surface => Contexts[ToolbarContext.SelectedIndex];
    private ToolbarProjection View(bool compact = false) => toolbarLayout.Project(Surface, compact,
        ToolbarHistory.IsChecked == true, LoupeMode.SelectedIndex != 2);

    private enum Tier { Primary, Group, Child }
    private sealed record Entry(string Id, Tier Tier);
    private Entry selected = new("ocr", Tier.Primary);
    private bool refreshing;
    private string[] peers = [];

    private void InitializeToolbar()
    {
        ToolbarPage.Content = Ui.Chinese ? "操作栏" : "Toolbar";
        ToolbarLayoutChoice.Content = Ui.Chinese ? "自定义操作栏" : "Customize toolbar";
        ToolbarLayoutChoice.Click += (_, _) =>
        {
            ToolbarPage.IsSelected = true;
            ToolbarPage.BringIntoView();
            ToolbarContext.Focus();
        };
        ToolbarContext.ItemsSource = Ui.Chinese
            ? new[] { "区域截图", "截图标注", "贴图编辑", "独立编辑器" }
            : new[] { "Region capture", "Inline annotation", "Pin editing", "Editor" };
        ToolbarContext.SelectedIndex = 0;
        AutomationProperties.SetName(ToolbarContext, Ui.Chinese ? "使用场景" : "Toolbar context");
        ToolbarCompact.Content = Ui.Chinese ? "紧凑预览" : "Compact preview";
        ToolbarHistory.Content = Ui.Chinese ? "有历史记录" : "History available";
        ToolbarHint.Text = Ui.Chinese ? "预览 · 点击图标定位操作或展开菜单，不会执行命令。"
            : "Preview · Select an icon or explore a menu. No commands will run.";
        ToolbarOrderLabel.Content = Ui.Chinese ? "一级操作栏" : "Primary toolbar";
        ToolbarGroupLabel.Content = Ui.Chinese ? "二级菜单" : "Secondary menus";
        ToolbarEmpty.Text = Ui.Chinese ? "选择一级操作，移入对应菜单。" : "Move a primary action into its menu to start.";
        ToolbarUp.Content = Ui.Chinese ? "← 前移" : "← Earlier";
        ToolbarDown.Content = Ui.Chinese ? "后移 →" : "Later →";
        ToolbarUp.ToolTip = "Ctrl + ←";
        ToolbarDown.ToolTip = "Ctrl + →";
        ToolbarLevel.ToolTip = "Enter";
        ToolbarReset.Content = Ui.Chinese ? "重置操作栏" : "Reset toolbar";
        ToolbarContext.SelectionChanged += (_, _) => RefreshToolbar();
        ToolbarHistory.Click += (_, _) => RefreshToolbar();
        StartTool.SelectionChanged += (_, _) => PreviewToolbar();
        Closed += (_, _) => PreviewMenu.IsOpen = false;
        PreviewMenu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            var parent = PreviewMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsSubmenuOpen);
            if (parent != null)
            {
                parent.IsSubmenuOpen = false;
                parent.Focus();
                return;
            }
            PreviewMenu.IsOpen = false;
            PreviewMenu.PlacementTarget?.Focus();
        };
        ToolbarCompact.Click += (_, _) => PreviewToolbar();
        LoupeMode.SelectionChanged += (_, _) => RefreshToolbar();
        foreach (var list in new[] { ToolbarOrder, ToolbarGroups, ToolbarChildren })
        {
            list.SelectionChanged += (_, _) =>
            {
                if (!refreshing && list.SelectedItem is ListBoxItem { Tag: Entry entry }) SelectEntry(entry);
            };
            list.PreviewKeyDown += ToolbarKey;
        }
        ToolbarUp.Click += (_, _) => MoveEntry(-1);
        ToolbarDown.Click += (_, _) => MoveEntry(1);
        ToolbarLevel.Click += (_, _) => ChangeLevel();
        ToolbarReset.Click += (_, _) =>
        {
            toolbarLayout = ToolbarLayout.Default;
            RefreshToolbar();
        };
        RefreshToolbar();
    }

    private void ToolbarKey(object sender, KeyEventArgs e)
    {
        // Enter in a selector must not bubble to the window's default Save button.
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Enter)
        {
            e.Handled = true;
            if (!e.IsRepeat && sender is ListBox { SelectedItem: ListBoxItem { Tag: Entry row } }
                && row == selected) ChangeLevel();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            if (sender is ListBox { SelectedItem: ListBoxItem { Tag: Entry row } } && row == selected)
                MoveEntry(e.Key == Key.Left ? -1 : 1);
        }
    }

    private void AddEntry(ListBox list, Entry entry)
    {
        string id = entry.Id;
        bool group = entry.Tier == Tier.Group;
        bool locked = !group && ToolbarRegistry.Get(id).Fixed;
        string name = group ? ToolbarLabels.Group(id) : NameOf(id);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = locked ? CommandIcon.Symbol("\uE72E") : ToolbarIcon(id, group);
        icon.Margin = new Thickness(0, 0, 6, 0);
        line.Children.Add(icon);
        line.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        var item = new ListBoxItem { Tag = entry, Content = line };
        if (locked) name += Ui.Chinese ? " · 固定" : " · Fixed";
        CommandIcon.DescribeAction(item, name);
        AutomationProperties.SetAutomationId(item, (group ? "ToolbarMenu-" : "ToolbarItem-") + id);
        list.Items.Add(item);
    }

    private void RefreshToolbar()
    {
        if (ToolbarContext.SelectedIndex < 0) return;
        bool refocus = ToolbarOrder.IsKeyboardFocusWithin || ToolbarGroups.IsKeyboardFocusWithin ||
            ToolbarChildren.IsKeyboardFocusWithin;
        var view = View();
        ToolbarHistory.Visibility = Surface == ToolbarSurface.Capture ? Visibility.Visible : Visibility.Collapsed;
        refreshing = true;
        ToolbarOrder.Items.Clear();
        ToolbarGroups.Items.Clear();
        foreach (var slot in Rows(view).SelectMany(row => row).Where(slot => !slot.Menu))
            AddEntry(ToolbarOrder, new(slot.Id, Tier.Primary));
        foreach (var group in view.Groups) AddEntry(ToolbarGroups, new(group.Id, Tier.Group));
        ToolbarEmpty.Visibility = view.Groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolbarGroups.Visibility = ToolbarChildren.Visibility =
            view.Groups.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        Entry fallback = selected.Tier == Tier.Group && view.Groups.Any(g => g.Id == selected.Id)
            ? selected : new(view.Primary.FirstOrDefault() ?? view.Fixed[0], Tier.Primary);
        if (view.Primary.Contains(selected.Id) || view.Fixed.Contains(selected.Id))
            fallback = new(selected.Id, Tier.Primary);
        else if (view.Groups.Any(g => g.Children.Contains(selected.Id)))
            fallback = new(selected.Id, Tier.Child);
        SelectEntry(fallback, refocus);
        PreviewToolbar();
    }

    private void SelectEntry(Entry entry, bool focus = false)
    {
        selected = entry;
        var view = View();
        string groupId = entry.Tier == Tier.Group ? entry.Id : ToolbarRegistry.Get(entry.Id).Group;
        var group = view.Groups.FirstOrDefault(g => g.Id == groupId) ?? view.Groups.FirstOrDefault();
        refreshing = true;
        if ((string?)ToolbarChildren.Tag != group?.Id || !ToolbarChildren.Items.Cast<ListBoxItem>()
            .Select(i => ((Entry)i.Tag).Id).SequenceEqual(group?.Children ?? []))
        {
            ToolbarChildren.Items.Clear();
            ToolbarChildren.Tag = group?.Id;
            if (group != null)
            {
                AutomationProperties.SetName(ToolbarChildren, ToolbarLabels.Group(group.Id));
                foreach (var id in group.Children) AddEntry(ToolbarChildren, new(id, Tier.Child));
            }
        }
        ListBoxItem? active = null;
        foreach (var list in new[] { ToolbarOrder, ToolbarGroups, ToolbarChildren })
        {
            var match = list.Items.Cast<ListBoxItem>().FirstOrDefault(item => entry.Equals(item.Tag));
            list.SelectedItem = match;
            active ??= match;
        }
        foreach (ListBoxItem item in ToolbarGroups.Items)
            item.FontWeight = ((Entry)item.Tag).Id == group?.Id ? FontWeights.Bold : FontWeights.Normal;
        refreshing = false;
        bool menu = entry.Tier == Tier.Group;
        bool locked = !menu && ToolbarRegistry.Get(entry.Id).Fixed;
        peers = entry.Tier switch
        {
            Tier.Group => view.Groups.Select(g => g.Id).ToArray(),
            Tier.Child => group!.Children.ToArray(),
            _ when locked => [],
            _ => view.Primary.Where(id => ToolbarRegistry.Get(id).Segment == ToolbarRegistry.Get(entry.Id).Segment).ToArray()
        };
        int index = Array.IndexOf(peers, entry.Id);
        string name = menu ? ToolbarLabels.Group(entry.Id) : NameOf(entry.Id);
        string section = entry.Tier switch
        {
            Tier.Child => ToolbarLabels.Group(groupId),
            Tier.Group => ToolbarGroupLabel.Content.ToString()!,
            _ when locked => "",
            _ => ToolbarRegistry.Get(entry.Id).Segment == "common"
                ? (Ui.Chinese ? "常用" : "Common") : ToolbarLabels.Group(groupId)
        };
        if (entry.Tier == Tier.Primary && active != null && ToolbarOrder.IsVisible)
            ToolbarOrder.ScrollIntoView(active);
        ToolbarPosition.Text = locked ? name + (Ui.Chinese ? " · 固定位置" : " · Fixed position")
            : $"{section}  /  {name}   {index + 1} / {peers.Length}";
        bool wasMoving = ToolbarUp.IsKeyboardFocused || ToolbarDown.IsKeyboardFocused || ToolbarLevel.IsKeyboardFocused;
        ToolbarUp.IsEnabled = index > 0;
        ToolbarDown.IsEnabled = index >= 0 && index + 1 < peers.Length;
        ToolbarLevel.IsEnabled = !locked && !menu;
        ToolbarLevel.Visibility = ToolbarLevel.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        ToolbarLevel.Content = entry.Tier == Tier.Child ? (Ui.Chinese ? "移至一级" : "Move to primary")
            : (Ui.Chinese ? "移至" : "Move to ") + ToolbarLabels.Group(groupId);
        if (focus || wasMoving && !(ToolbarUp.IsKeyboardFocused || ToolbarDown.IsKeyboardFocused || ToolbarLevel.IsKeyboardFocused))
            active?.Focus();
    }

    private void ChangeLevel()
    {
        if (selected.Tier == Tier.Group || ToolbarRegistry.Get(selected.Id).Fixed) return;
        toolbarLayout = OrderedDraft().Toggle(selected.Id);
        RefreshToolbar();
    }

    // Materialize Alpha's distinct annotation order only on a deliberate common-action edit.
    private ToolbarLayout OrderedDraft() =>
        selected.Tier == Tier.Primary && !toolbarLayout.SharedOrder && Surface != ToolbarSurface.Capture &&
        ToolbarRegistry.Get(selected.Id).Segment == "common"
            ? toolbarLayout with { Primary = ReplaceVisible(toolbarLayout.Primary, peers), SharedOrder = true }
            : toolbarLayout;

    private static string ReplaceVisible(string csv, string[] ordered)
    {
        int next = 0;
        return string.Join(',', csv.Split(',').Select(id => ordered.Contains(id) ? ordered[next++] : id));
    }

    private void MoveEntry(int delta)
    {
        int i = Array.IndexOf(peers, selected.Id);
        if (i < 0 || i + delta < 0 || i + delta >= peers.Length) return;
        var draft = OrderedDraft();
        var order = peers.ToArray();
        (order[i], order[i + delta]) = (order[i + delta], order[i]);
        // Swap only projected slots. Commands hidden on this surface keep their positions.
        toolbarLayout = ToolbarLayout.Normalize(selected.Tier switch
        {
            Tier.Group => draft with { Groups = ReplaceVisible(draft.Groups, order) },
            Tier.Child => draft with { Secondary = ReplaceVisible(draft.Secondary, order) },
            _ => draft with { Primary = ReplaceVisible(draft.Primary, order) }
        });
        RefreshToolbar();
    }
}
