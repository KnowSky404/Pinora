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
    private ToolbarProjection View() => toolbarLayout.Project(includeHidden: true);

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
        // Enter belongs to the focused toolbar control, including during a list rebuild.
        ToolbarPage.Selected += (_, _) => SaveButton.IsDefault = false;
        ToolbarPage.Unselected += (_, _) => SaveButton.IsDefault = true;
        ToolbarLayoutChoice.Content = Ui.Chinese ? "自定义操作栏" : "Customize toolbar";
        ToolbarLayoutChoice.Click += (_, _) =>
        {
            ToolbarPage.IsSelected = true;
            ToolbarPage.BringIntoView();
            ToolbarCompact.Focus();
        };
        ToolbarCompact.Content = Ui.Chinese ? "预览窄屏布局" : "Preview narrow toolbar";
        CommandIcon.DescribeAction(ToolbarCompact, (string)ToolbarCompact.Content, Ui.Chinese
            ? $"空间不足时，可移动的操作会收进「{Ui.CaptureMoreActions}」菜单。此选项只切换预览，不会改变实际布局。"
            : $"When space is limited, movable commands go into “{Ui.CaptureMoreActions}”. This only changes the preview.");
        ToolbarPinHint.Text = Ui.Chinese ? "编辑贴图时，可按 Enter 应用修改。"
            : "Press Enter to apply changes when editing a pin.";
        ToolbarOrderLabel.Content = Ui.Chinese ? "一级操作栏" : "Primary toolbar";
        ToolbarOrderHint.Text = Ui.Chinese
            ? "删除线表示隐藏，按空格切换显示。悬停在禁用按钮上可查看原因。拖动或按 Ctrl + ← / → 排序。"
            : "Strikethrough means hidden. Press Space to show or hide. Hover over a disabled button to learn why. Drag or press Ctrl + ← / → to reorder.";
        ToolbarUp.Content = Ui.Chinese ? "← 前移" : "← Earlier";
        ToolbarDown.Content = Ui.Chinese ? "后移 →" : "Later →";
        ToolbarDestination.Content = Ui.Chinese ? "移入菜单 ▾" : "Move to menu ▾";
        ToolbarLevel.Content = Ui.Chinese ? "移至一级" : "Move to primary";
        ToolbarReset.Content = Ui.Chinese ? "重置操作栏" : "Reset toolbar";
        StartTool.SelectionChanged += (_, _) => PreviewToolbar();
        Closed += (_, _) => PreviewMenu.IsOpen = ToolbarDestinations.IsOpen = false;
        PreviewMenu.Opened += (_, _) =>
        {
            if (ToolbarCompact.IsChecked != true) return;
            var match = PreviewMenu.Items.OfType<MenuItem>().FirstOrDefault(item => Equals(item.Tag, CompactPreviewTarget()));
            match?.Focus();
            match?.BringIntoView();
        };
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
        ToolbarCompact.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None) return;
            ToolbarCompact.IsChecked = ToolbarCompact.IsChecked != true;
            PreviewToolbar();
        };
        ToolbarVisibility.Click += (_, _) => ToggleVisibility();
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

    private void ToggleVisibility()
    {
        if (!ToolbarRegistry.CanHide(selected)) return;
        toolbarLayout = toolbarLayout.SetHidden(selected, !toolbarLayout.IsHidden(selected));
        RefreshToolbar();
    }

    private void ToolbarKey(object sender, KeyEventArgs e)
    {
        // Enter in a selector must not bubble to the window's default Save button.
        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            if (e.IsRepeat || sender is not ListBox { SelectedItem: ListBoxItem row } ||
                !Equals(row.Tag, selected)) return;
            if (e.Key == Key.Space)
            {
                if (Keyboard.Modifiers == ModifierKeys.None) ToggleVisibility();
                return;
            }
            if (IsFixed(selected)) return;
            if (IsMenu(selected))
            {
                if (ToolbarChildren.Items.Count > 0)
                    SelectEntry((string)((ListBoxItem)ToolbarChildren.Items[0]).Tag, focus: true);
            }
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

    private string VisibilityStatus(string id, ToolbarGroup? group)
    {
        bool hidden = toolbarLayout.IsHidden(id);
        if (group != null && group.Id != id && toolbarLayout.IsHidden(group.Id))
            return hidden ? (Ui.Chinese ? "本项和菜单均已隐藏" : "Item and menu hidden")
                : (Ui.Chinese ? "随菜单隐藏" : "Hidden by menu");
        if (hidden) return Ui.Chinese ? "已隐藏" : "Hidden";
        if (group?.Id == id && group.Children.All(toolbarLayout.IsHidden))
            return Ui.Chinese ? "子项均已隐藏" : "All items hidden";
        return "";
    }

    private void AddEntry(ListBox list, string id, ToolbarGroup? group)
    {
        bool menu = IsMenu(id), locked = IsFixed(id);
        string name = menu ? ToolbarLabels.Group(id) : NameOf(id);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = locked ? CommandIcon.Symbol("\uE72E") : ToolbarIcon(id, menu);
        icon.Margin = new Thickness(0, 0, 6, 0);
        line.Children.Add(icon);
        var caption = new TextBlock { Text = name, MaxWidth = 172, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        line.Children.Add(caption);
        var item = new ListBoxItem { Tag = id, Content = line };
        string status = VisibilityStatus(id, group);
        if (status.Length > 0)
        {
            item.SetResourceReference(Control.ForegroundProperty, "Muted");
            // In high contrast, muted and normal text share the same system brush.
            caption.TextDecorations = TextDecorations.Strikethrough;
        }
        AutomationProperties.SetItemStatus(item, status);
        if (locked) name += Ui.Chinese ? " · 固定位置" : " · Fixed position";
        if (menu) name += Ui.Chinese ? " · 菜单" : " · Menu";
        string shortcut = locked || (menu && group?.Children.Count == 0) ? ""
            : menu ? (Ui.Chinese ? "Enter 查看操作" : "Enter to view items")
            : list == ToolbarChildren ? (Ui.Chinese ? "Enter 移至一级 · Shift + Enter 换组" : "Enter for primary · Shift + Enter to change menu")
            : (Ui.Chinese ? "Enter 移入菜单" : "Enter to move into a menu");
        if (ToolbarRegistry.CanHide(id))
        {
            if (shortcut.Length > 0) shortcut += " · ";
            shortcut += Ui.Chinese ? "空格显示或隐藏" : "Space to show or hide";
        }
        CommandIcon.DescribeAction(item, name, shortcut.Length == 0 ? name : name + "\n" + shortcut);
        AutomationProperties.SetAutomationId(item, (menu ? "ToolbarMenu-" : "ToolbarItem-") + id);
        if (!locked) EnableToolbarDrag(item);
        list.Items.Add(item);
    }

    private void RefreshToolbar(bool focus = false)
    {
        focus |= ToolbarOrder.IsKeyboardFocusWithin || ToolbarChildren.IsKeyboardFocusWithin;
        var view = View();
        ToolbarDestinations.IsOpen = false;
        refreshing = true;
        ToolbarOrder.Items.Clear();
        ToolbarChildren.Items.Clear();
        foreach (string id in view.Row) AddEntry(ToolbarOrder, id, view.Groups.FirstOrDefault(g => g.Id == id));
        if (!view.Row.Contains(selected) && !view.Groups.Any(g => g.Children.Contains(selected)))
            selected = view.Row.FirstOrDefault(id => !IsFixed(id)) ?? view.Row[0];
        SelectEntry(selected, focus, rebuildPreview: true);
        UpdateDraft();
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
                foreach (string key in group.Children) AddEntry(ToolbarChildren, key, group);
        }
        string? category = group == null ? null : ToolbarLabels.Group(group.Id);
        ToolbarGroupLabel.Content = category == null ? (Ui.Chinese ? "二级菜单" : "Menu items")
            : (Ui.Chinese ? "二级菜单 · " : "Menu items · ") + category;
        ToolbarEmpty.Text = view.Groups.Count == 0
            ? (Ui.Chinese ? "选择操作，再点“移入菜单”添加首项。" : "Select an action and choose Move to menu to add the first item.")
            : (Ui.Chinese ? "选择带下箭头的菜单，查看或调整其中的操作。" : "Select a menu with a down arrow to edit its items.");
        bool hasItems = group is { Children.Count: > 0 };
        if (group != null && !hasItems)
            ToolbarEmpty.Text = Ui.Chinese ? "此菜单为空。添加操作并显示菜单后，入口会出现在预览中。"
                : "This menu is empty. Add an action and show the menu to see it in the preview.";
        ToolbarEmpty.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ToolbarChildren.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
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
        string fixedReason = Ui.Chinese ? "此项的位置固定。" : "This item has a fixed position.";
        CommandIcon.DescribeAction(ToolbarUp, (string)ToolbarUp.Content, locked ? fixedReason :
            ToolbarUp.IsEnabled ? "Ctrl + ←" : Ui.Chinese ? "已是首个可移动项。" : "Already the first movable item.");
        CommandIcon.DescribeAction(ToolbarDown, (string)ToolbarDown.Content, locked ? fixedReason :
            ToolbarDown.IsEnabled ? "Ctrl + →" : Ui.Chinese ? "已是最后一个可移动项。" : "Already the last movable item.");
        CommandIcon.DescribeAction(ToolbarDestination, (string)ToolbarDestination.Content, locked ? fixedReason :
            menu ? (Ui.Chinese ? "菜单不能移入其他菜单。" : "Menus cannot be nested.") : child ? "Shift + Enter" : "Enter");
        CommandIcon.DescribeAction(ToolbarLevel, (string)ToolbarLevel.Content,
            child ? "Enter" : Ui.Chinese ? "此项已在一级操作栏。" : "Already on the primary toolbar.");
        ToolbarVisibility.IsEnabled = ToolbarRegistry.CanHide(id);
        ToolbarVisibility.Content = toolbarLayout.IsHidden(id) ? (Ui.Chinese ? "显示" : "Show") : (Ui.Chinese ? "隐藏" : "Hide");
        string help = !ToolbarVisibility.IsEnabled ? (Ui.Chinese ? "此项始终显示" : "Always visible")
            : child && toolbarLayout.IsHidden(group!.Id)
                ? (Ui.Chinese ? "重新显示菜单后，子项的显示偏好才会生效。" : "The item preference applies when the menu is shown again.")
                : (Ui.Chinese ? "隐藏后仍可在列表中恢复原位，快捷键不受影响。" : "Hidden items stay in this list. Their shortcuts still work.");
        CommandIcon.DescribeAction(ToolbarVisibility, ToolbarVisibility.Content + " · " + name, help);
        if (rebuildPreview) PreviewToolbar();
        else MarkPreview();
        if (active != null && ToolbarOrder.IsVisible && (focus || wasMoving && !ToolbarActions.IsKeyboardFocusWithin))
        {
            active.UpdateLayout();
            active.Focus();
            active.BringIntoView();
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
            var destination = view.Groups.FirstOrDefault(g => g.Id == group);
            bool currentGroup = destination?.Children.Contains(selected) == true;
            string label = ToolbarLabels.Group(group);
            if (destination == null || destination.Children.Count == 0) label += Ui.Chinese ? " · 空菜单" : " · Empty";
            var item = new MenuItem { Header = label, IsEnabled = !currentGroup, IsChecked = currentGroup,
                Icon = CommandIcon.Symbol(ToolbarLabels.Glyph(group)), MinHeight = 32 };
            if (currentGroup)
                CommandIcon.DescribeAction(item, label, Ui.Chinese ? "此项已在该菜单中。" : "Already in this menu.");
            if (toolbarLayout.IsHidden(group))
            {
                item.SetResourceReference(Control.ForegroundProperty, "Muted");
                AutomationProperties.SetItemStatus(item, Ui.Chinese ? "已隐藏" : "Hidden");
            }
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
