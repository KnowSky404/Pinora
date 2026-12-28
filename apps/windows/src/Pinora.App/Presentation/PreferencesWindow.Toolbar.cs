using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    // The editor always works on the full row. Compact mode changes only the preview.
    private string selected = "drawing";
    private bool refreshing;
    private string[] peers = [];
    internal ContextMenu ToolbarDestinations { get; } = new() { Placement = PlacementMode.Bottom };

    private static bool IsMenu(string id) => ToolbarRegistry.Groups.Contains(id);
    private static bool IsFixed(string id) => !IsMenu(id) && ToolbarRegistry.Get(id).Fixed;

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
        ToolbarHint.Text = Ui.Chinese ? "点击预览定位，不会执行命令。各场景共用布局。"
            : "Select an icon without running it. All views share one layout.";
        ToolbarOrderLabel.Content = Ui.Chinese ? "一级操作栏" : "Primary toolbar";
        ToolbarOrderHint.Text = Ui.Chinese ? "拖动排序或移入菜单 · Ctrl + ← / → 排序"
            : "Drag to reorder or move into a menu · Ctrl + ← / → to reorder";
        ToolbarUp.Content = Ui.Chinese ? "← 前移" : "← Earlier";
        ToolbarDown.Content = Ui.Chinese ? "后移 →" : "Later →";
        ToolbarUp.ToolTip = "Ctrl + ←";
        ToolbarDown.ToolTip = "Ctrl + →";
        ToolbarDestination.Content = Ui.Chinese ? "移入菜单 ▾" : "Move to menu ▾";
        ToolbarLevel.Content = Ui.Chinese ? "移至一级" : "Move to primary";
        ToolbarLevel.ToolTip = "Enter";
        ToolbarReset.Content = Ui.Chinese ? "重置操作栏" : "Reset toolbar";
        ToolbarContext.SelectionChanged += (_, _) => RefreshToolbar();
        ToolbarHistory.Click += (_, _) => RefreshToolbar();
        StartTool.SelectionChanged += (_, _) => PreviewToolbar();
        Closed += (_, _) => PreviewMenu.IsOpen = ToolbarDestinations.IsOpen = false;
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
        foreach (var list in new[] { ToolbarOrder, ToolbarChildren })
        {
            list.SelectionChanged += (_, _) =>
            {
                if (!refreshing && list.SelectedItem is ListBoxItem { Tag: string id }) SelectEntry(id);
            };
            list.PreviewKeyDown += ToolbarKey;
        }
        ToolbarUp.Click += (_, _) => MoveEntry(-1);
        ToolbarDown.Click += (_, _) => MoveEntry(1);
        ToolbarDestination.Click += (_, _) => ShowDestinations(ToolbarDestination);
        ToolbarLevel.Click += (_, _) => PlaceEntry(null);
        ToolbarReset.Click += (_, _) =>
        {
            toolbarLayout = ToolbarLayout.Default;
            selected = "drawing";
            RefreshToolbar();
        };
        RefreshToolbar();
    }

    private void ToolbarKey(object sender, KeyEventArgs e)
    {
        // Enter in a selector must not bubble to the window's default Save button.
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (e.IsRepeat || sender is not ListBox { SelectedItem: ListBoxItem row } ||
                !Equals(row.Tag, selected) || IsFixed(selected)) return;
            if (IsMenu(selected)) SelectEntry((string)((ListBoxItem)ToolbarChildren.Items[0]).Tag, focus: true);
            else if (sender == ToolbarChildren && Keyboard.Modifiers == ModifierKeys.None) PlaceEntry(null);
            else if (Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift) ShowDestinations(row);
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            if (sender is ListBox { SelectedItem: ListBoxItem row } && Equals(row.Tag, selected))
                MoveEntry(e.Key == Key.Left ? -1 : 1);
        }
    }

    private void AddEntry(ListBox list, string id)
    {
        bool menu = IsMenu(id), locked = IsFixed(id);
        string name = menu ? ToolbarLabels.Group(id) : NameOf(id);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = locked ? CommandIcon.Symbol("\uE72E") : ToolbarIcon(id, menu);
        icon.Margin = new Thickness(0, 0, 6, 0);
        line.Children.Add(icon);
        line.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 172, TextTrimming = TextTrimming.CharacterEllipsis });
        var item = new ListBoxItem { Tag = id, Content = line };
        if (locked) name += Ui.Chinese ? " · 固定" : " · Fixed";
        if (menu) name += Ui.Chinese ? " · 菜单" : " · Menu";
        string shortcut = menu ? (Ui.Chinese ? "Enter 查看操作" : "Enter to view items")
            : list == ToolbarChildren ? (Ui.Chinese ? "Enter 移至一级 · Shift + Enter 换组" : "Enter for primary · Shift + Enter to change menu")
            : (Ui.Chinese ? "Enter 移入菜单" : "Enter to move into a menu");
        CommandIcon.DescribeAction(item, name, locked ? name : name + "\n" + shortcut);
        AutomationProperties.SetAutomationId(item, (menu ? "ToolbarMenu-" : "ToolbarItem-") + id);
        if (!locked) EnableToolbarDrag(item);
        list.Items.Add(item);
    }

    private void RefreshToolbar(bool focus = false)
    {
        if (ToolbarContext.SelectedIndex < 0) return;
        focus |= ToolbarOrder.IsKeyboardFocusWithin || ToolbarChildren.IsKeyboardFocusWithin;
        var view = View();
        ToolbarHistory.Visibility = Surface == ToolbarSurface.Capture ? Visibility.Visible : Visibility.Collapsed;
        ToolbarDestinations.IsOpen = false;
        refreshing = true;
        ToolbarOrder.Items.Clear();
        ToolbarChildren.Items.Clear();
        foreach (string id in view.Row) AddEntry(ToolbarOrder, id);
        if (!view.Row.Contains(selected) && !view.Groups.Any(g => g.Children.Contains(selected)))
            selected = view.Row.FirstOrDefault(id => !IsFixed(id)) ?? view.Row[0];
        SelectEntry(selected, focus, rebuildPreview: true);
    }

    private void SelectEntry(string id, bool focus = false, bool rebuildPreview = false)
    {
        selected = id;
        var view = View();
        bool menu = IsMenu(id), locked = IsFixed(id), child = !view.Row.Contains(id);
        var group = view.Groups.FirstOrDefault(g => g.Id == id || g.Children.Contains(id));
        refreshing = true;
        if (!ToolbarChildren.Items.Cast<ListBoxItem>().Select(i => (string)i.Tag).SequenceEqual(group?.Children ?? []))
        {
            ToolbarChildren.Items.Clear();
            if (group != null)
                foreach (string key in group.Children) AddEntry(ToolbarChildren, key);
        }
        string? category = group == null ? null : ToolbarLabels.Group(group.Id);
        ToolbarGroupLabel.Content = category == null ? (Ui.Chinese ? "二级菜单" : "Menu items")
            : (Ui.Chinese ? "二级菜单 · " : "Menu items · ") + category;
        ToolbarEmpty.Text = view.Groups.Count == 0
            ? (Ui.Chinese ? "选择操作，再点“移入菜单”添加首项。" : "Select an action and choose Move to menu to add the first item.")
            : (Ui.Chinese ? "选择带下箭头的菜单，查看或调整其中的操作。" : "Select a menu with a down arrow to edit its items.");
        ToolbarEmpty.Visibility = group == null ? Visibility.Visible : Visibility.Collapsed;
        ToolbarChildren.Visibility = group == null ? Visibility.Collapsed : Visibility.Visible;
        ListBoxItem? active = null;
        foreach (var list in new[] { ToolbarOrder, ToolbarChildren })
        {
            var match = list.Items.Cast<ListBoxItem>().FirstOrDefault(item => Equals(id, item.Tag));
            list.SelectedItem = match;
            active ??= match;
        }
        foreach (ListBoxItem item in ToolbarOrder.Items)
            item.FontWeight = Equals(item.Tag, group?.Id) ? FontWeights.SemiBold : FontWeights.Normal;
        refreshing = false;

        peers = child ? group!.Children.ToArray() : view.Row.Where(key => !IsFixed(key)).ToArray();
        int index = Array.IndexOf(peers, id);
        string name = menu ? ToolbarLabels.Group(id) : NameOf(id);
        string section = child ? category! : (string)ToolbarOrderLabel.Content;
        var positions = child ? peers : view.Row.ToArray();
        ToolbarPosition.Text = locked ? name + (Ui.Chinese ? " · 固定位置" : " · Fixed position")
            : $"{section}  /  {name}   {Array.IndexOf(positions, id) + 1} / {positions.Length}";
        bool wasMoving = ToolbarActions.IsKeyboardFocusWithin;
        ToolbarUp.IsEnabled = index > 0;
        ToolbarDown.IsEnabled = index >= 0 && index + 1 < peers.Length;
        ToolbarDestination.IsEnabled = !locked && !menu;
        ToolbarLevel.IsEnabled = child;
        if (rebuildPreview) PreviewToolbar();
        else MarkPreview(group?.Id ?? id, locked);
        if (active != null && ToolbarOrder.IsVisible)
        {
            (child ? ToolbarChildren : ToolbarOrder).ScrollIntoView(active);
            if (focus || wasMoving && !ToolbarActions.IsKeyboardFocusWithin)
            {
                active.UpdateLayout();
                active.Focus();
            }
        }
    }

    private void ShowDestinations(FrameworkElement anchor)
    {
        var view = View();
        ToolbarDestinations.Items.Clear();
        ToolbarDestinations.PlacementTarget = anchor;
        AutomationProperties.SetName(ToolbarDestinations, (string)ToolbarDestination.Content);
        foreach (string group in ToolbarRegistry.Groups)
        {
            var visible = view.Groups.FirstOrDefault(g => g.Id == group);
            bool currentGroup = visible?.Children.Contains(selected) == true;
            string label = ToolbarLabels.Group(group);
            if (visible == null) label += Ui.Chinese ? " · 当前为空" : " · Empty in this view";
            var item = new MenuItem { Header = label, IsEnabled = !currentGroup, IsChecked = currentGroup,
                Icon = CommandIcon.Symbol(ToolbarLabels.Glyph(group)), MinHeight = 32 };
            AutomationProperties.SetAutomationId(item, "ToolbarDestination-" + group);
            item.Click += (_, _) => PlaceEntry(group);
            ToolbarDestinations.Items.Add(item);
        }
        ToolbarDestinations.IsOpen = true;
    }

    private void PlaceEntry(string? group)
    {
        toolbarLayout = toolbarLayout.Place(selected, group);
        RefreshToolbar(focus: true);
    }

    private void MoveEntry(int delta)
    {
        int i = Array.IndexOf(peers, selected);
        if (i < 0 || i + delta < 0 || i + delta >= peers.Length) return;
        toolbarLayout = toolbarLayout.Swap(selected, peers[i + delta]);
        RefreshToolbar();
    }
}
