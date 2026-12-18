using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private void EditToolbarLayout()
    {
        var order = toolbarLayout.OrderedActions().ToList();
        var overflow = order.Where(toolbarLayout.IsOverflowOnly).ToHashSet();
        var actions = new ListBox { MinHeight = 155 };
        var overflowOnly = new CheckBox
        {
            Content = Ui.Chinese ? "选中动作只显示在更多菜单" : "Show selected action only in More",
            Margin = new Thickness(0, 8, 0, 8)
        };
        var content = new StackPanel { Margin = new Thickness(14) };
        var buttons = new WrapPanel();
        var dialog = new Window
        {
            Title = Ui.Chinese ? "自定义操作栏" : "Customize capture toolbar",
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Width = 430, Content = content
        };
        AutomationProperties.SetName(actions, Ui.Chinese ? "可选截图动作" : "Optional capture actions");
        content.Children.Add(actions);
        content.Children.Add(overflowOnly);
        content.Children.Add(buttons);

        string Label(string id) => id switch
        {
            "quick-save" => Ui.QuickSaveQ,
            "scan" => Ui.ReadQRAndBarcodesOfflineB,
            "scroll" => Ui.CaptureAScrollingWindowL,
            "upload" => Ui.ReviewBeforeUploadingToMicroBin,
            "size" => Ui.ExactPositionAndDimensionsG,
            _ => Ui.CaptureReplayHistory
        };

        void Refresh(int selected)
        {
            actions.ItemsSource = order.Select(Label).ToArray();
            actions.SelectedIndex = selected;
        }

        void Move(int direction)
        {
            int from = actions.SelectedIndex, to = from + direction;
            if (from < 0 || to < 0 || to >= order.Count) return;
            (order[from], order[to]) = (order[to], order[from]);
            Refresh(to);
        }

        void AddButton(string label, System.Action action, bool cancel = false)
        {
            var button = new Button { Content = label, IsCancel = cancel, Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (_, _) => action();
            buttons.Children.Add(button);
        }

        actions.SelectionChanged += (_, _) =>
        {
            int selected = actions.SelectedIndex;
            overflowOnly.IsEnabled = selected >= 0;
            overflowOnly.IsChecked = selected >= 0 && overflow.Contains(order[selected]);
        };
        overflowOnly.Click += (_, _) =>
        {
            int selected = actions.SelectedIndex;
            if (selected < 0) return;
            if (overflowOnly.IsChecked == true) overflow.Add(order[selected]);
            else overflow.Remove(order[selected]);
        };

        AddButton(Ui.Chinese ? "前移" : "Move up", () => Move(-1));
        AddButton(Ui.Chinese ? "后移" : "Move down", () => Move(1));
        AddButton(Ui.Chinese ? "恢复默认" : "Reset", () =>
        {
            order = new CaptureToolbarPreferences().OrderedActions().ToList();
            overflow.Clear();
            Refresh(0);
        });
        AddButton(Ui.Chinese ? "应用" : "Apply", () => dialog.DialogResult = true);
        AddButton(Ui.Chinese ? "取消" : "Cancel", () => dialog.DialogResult = false, cancel: true);
        Refresh(0);
        if (dialog.ShowDialog() == true)
            toolbarLayout = new(string.Join(",", order), string.Join(",", order.Where(overflow.Contains)));
    }
}
