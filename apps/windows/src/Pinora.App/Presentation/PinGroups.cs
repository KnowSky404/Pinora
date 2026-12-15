using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindows
{
    internal sealed record Folder(int Id, string Name);
    private readonly List<Folder> groups = Enumerable.Range(1, 3)
        .Select(id => new Folder(id, (Ui.Chinese ? "分组 " : "Group ") + id)).ToList();
    internal IReadOnlyList<Folder> Groups => groups;
    internal int CurrentGroup { get; private set; } = 1;
    private int nextId = 4;
    private readonly Dictionary<int, Window[]> isolated = [];

    internal bool NameGroup(int? id, string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 32 || name.Any(char.IsControl) ||
            groups.Any(g => g.Id != id && g.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return false;
        if (id == null)
        {
            if (groups.Count >= 32) return false;
            groups.Add(new(nextId++, name));
            return true;
        }
        int index = groups.FindIndex(g => g.Id == id);
        if (index < 0) return false;
        groups[index] = new(id.Value, name);
        return true;
    }

    internal bool DeleteGroup(int id) => id != 1 && id != CurrentGroup &&
        open.All(pin => pin.Group != id) && groups.RemoveAll(g => g.Id == id) == 1;

    internal void ShiftGroup(int id, int delta)
    {
        int index = groups.FindIndex(g => g.Id == id);
        int to = index + delta;
        if (index < 0 || to < 0 || to >= groups.Count) return;
        (groups[index], groups[to]) = (groups[to], groups[index]);
    }

    internal void SelectGroup(int id, bool selected)
    {
        foreach (var pin in open.Where(pin => pin.Group == id && (!selected || pin.IsVisible)))
            pin.Selected = selected;
    }

    internal void FocusSelected(int id)
    {
        if (isolated.ContainsKey(id)) return;
        var stack = Ordered().OfType<PinWindow>().Where(pin => pin.Group == id && pin.IsVisible).ToArray();
        if (!stack.Any(pin => pin.Selected)) return;
        isolated[id] = stack;
        foreach (var pin in stack.Where(pin => !pin.Selected)) pin.Hide();
    }

    internal void LeaveFocus(PinWindow window)
    {
        if (!isolated.TryGetValue(window.Group, out var stack) || !stack.Contains(window)) return;
        var remaining = stack.Where(pin => pin != window).ToArray();
        if (remaining.Length == 0) isolated.Remove(window.Group);
        else isolated[window.Group] = remaining;
    }

    internal void RestoreGroup(int id)
    {
        if (!isolated.Remove(id, out var stack)) return;
        var active = stack.OfType<PinWindow>().Where(pin => IsOpen(pin) && pin.Group == id).ToArray();
        HideVisible(active);
        RestoreAfterCapture(active);
    }

    internal void ManageGroups()
    {
        string T(string zh, string en) => Ui.Chinese ? zh : en;
        var panel = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window { Title = T("贴图分组", "Pin groups"),
            Width = 440, Height = 520, MinWidth = 300, MinHeight = 220,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        dialog.SetResourceReference(FrameworkElement.StyleProperty, "Dialog");
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            dialog.Close();
        };
        var list = new ListBox { Height = 176, DisplayMemberPath = nameof(Folder.Name) };
        var name = new TextBox { MaxLength = 32, Padding = new Thickness(6), Margin = new Thickness(0,8,0,8) };
        var row = new WrapPanel();
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,0) };
        panel.Children.Add(list);
        panel.Children.Add(name);
        panel.Children.Add(row);
        panel.Children.Add(note);
        int Id() => (list.SelectedItem as Folder)?.Id ?? CurrentGroup;
        void Refresh(int id)
        {
            list.ItemsSource = groups.ToArray();
            list.SelectedItem = groups.FirstOrDefault(g => g.Id == id) ?? groups.First(g => g.Id == CurrentGroup);
            list.ScrollIntoView(list.SelectedItem);
        }
        System.Windows.Automation.AutomationProperties.SetName(name, T("分组名称","Group name"));
        list.SelectionChanged += (_, _) => name.Text = (list.SelectedItem as Folder)?.Name ?? "";
        void Button(string title, Action action)
        {
            var button = new Button { Content = title, Padding = new Thickness(8,5,8,5) };
            button.Click += (_, _) => { note.Text = ""; action(); };
            row.Children.Add(button);
        }
        void Save(bool create)
        {
            int id = Id();
            if (NameGroup(create ? null : id, name.Text)) Refresh(create ? groups[^1].Id : id);
            else note.Text = T("请填写不重复的名称，最多 32 组。", "Enter a unique name. Maximum 32 groups.");
        }
        Button(T("新建","New"), () => Save(true));
        Button(T("改名","Rename"), () => Save(false));
        Button(T("上移","Up"), () => { int id = Id(); ShiftGroup(id,-1); Refresh(id); });
        Button(T("下移","Down"), () => { int id = Id(); ShiftGroup(id,1); Refresh(id); });
        Button(T("删除","Delete"), () =>
        {
            if (DeleteGroup(Id())) Refresh(CurrentGroup);
            else note.Text = T("只能删除非默认、非当前的空分组。","Keep the default, current and non-empty groups.");
        });
        Button(T("切换到此组","Switch to group"), () => { Isolate(Id()); dialog.Close(); });
        Button(Ui.ShowAllGroups, () => { ShowAll(); dialog.Close(); });
        bool writing = false;
        dialog.Closing += (_, e) => e.Cancel = writing;
        async void Store(bool forget)
        {
            if (writing) return;
            string message = forget
                ? T("删除本机保存的分组？本次运行不受影响。", "Delete the saved groups? Current groups will stay open.")
                : T("加密保存当前组、名称和顺序，下次启动时恢复？不保存贴图。", "Save names, order and active group encrypted for next startup? No images are stored.");
            if (MessageBox.Show(dialog, message, dialog.Title, MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var snapshot = Layout();
            writing = true;
            panel.IsEnabled = false;
            try
            {
                if (forget) await Task.Run(SavedGroups.Forget);
                else await Task.Run(() => SavedGroups.Save(snapshot));
                note.Text = forget ? T("已删除保存的分组。","Saved groups deleted.") :
                    T("已保存。再次修改后请重新保存。","Saved. Save again after changes.");
            }
            catch (Exception) { note.Text = T("无法更新分组文件。请检查权限和已有文件。","Cannot update saved groups. Check permissions and the existing file."); }
            finally { panel.IsEnabled = true; writing = false; }
        }
        Button(T("保存分组…","Save groups…"), () => Store(false));
        Button(T("删除已保存分组…","Forget saved groups…"), () => Store(true));
        Refresh(CurrentGroup);
        DialogLayout.Track(dialog);
        dialog.ShowDialog();
    }
}

internal sealed partial class PinWindow
{
    private readonly Border selectionRing = new() { IsHitTestVisible = false, BorderThickness = new Thickness(3),
        BorderBrush = Brushes.DeepSkyBlue, Visibility = Visibility.Collapsed };
    internal bool Selected
    {
        get => selectionRing.Visibility == Visibility.Visible;
        set => selectionRing.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void MoveTo(int id)
    {
        if (Group != id) manager.LeaveFocus(this);
        Selected = false;
        Group = id;
        UpdateTitle();
    }

    private void GroupMenu(ContextMenu menu, PinWindows pins)
    {
        string T(string zh, string en) => Ui.Chinese ? zh : en;
        var group = new MenuItem { Header = T("分组与多选","Groups and selection") };
        menu.Items.Add(group);
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            group.Items.Add(item);
        }
        void Update()
        {
            group.Items.Clear();
            Add(Selected ? T("取消选中","Deselect") : T("选中此贴图","Select pin"), () => Selected = !Selected);
            Add(T("全选本组可见贴图","Select visible pins"), () => pins.SelectGroup(Group, true));
            Add(T("清除本组选中","Clear group selection"), () => pins.SelectGroup(Group, false));
            Add(T("仅显示本组选中项","Focus selected pins"), () => pins.FocusSelected(Group));
            Add(T("恢复本组临时隐藏项","Restore hidden peers"), () => pins.RestoreGroup(Group));
            Add(Ui.ShowOnlyThisGroup, () => pins.Isolate(Group));
            Add(Ui.ShowAllGroups, pins.ShowAll);
            Add(T("管理分组…","Manage groups…"), () => pins.ManageGroups());
            foreach (var folder in pins.Groups)
            {
                int id = folder.Id;
                Add((Group == id ? T("当前组 · ","Current · ") : T("移至 · ","Move to · ")) + folder.Name.Replace("_","__"),
                    () => MoveTo(id));
            }
        }
        menu.Opened += (_, _) => Update();
        Update();
    }
}
