using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    internal sealed record GuideRow(string Gesture, string Action)
    {
        public override string ToString() => $"{Action} · {Gesture}";
    }

    private void SetCaptureGuide(CapturePreferences saved)
    {
        bool zh = Ui.Chinese;
        CaptureSteps.Text = zh
            ? "拖动框选，按 C 复制、E 标注或 Backspace 重选。"
            : "Drag to select. Press C to copy, E to annotate or Backspace to select again.";
        string title = zh ? "截图与标注快捷键" : "Capture and annotation shortcuts";
        CaptureGuide.Header = title;
        AutomationProperties.SetName(CaptureGuide, title);
        SelectionTitle.Text = zh ? "框选后 · 按已保存的设置" : "After selecting a region · Saved settings";
        GuideRow[] selection =
        [
            new("Enter", saved.EditOnDone ? zh ? "开始标注" : "Start annotating" : zh ? "复制截图" : "Copy the capture"),
            new(zh ? "双击选区" : "Double-click", saved.DoubleClickCopy ? zh ? "复制截图" : "Copy the capture"
                : zh ? "双击复制已关闭，可按 C 复制" : "Double-click copy is off. Press C to copy."),
            new("Ctrl+A", zh ? "选中指针所在屏幕，再按一次选中整个桌面" : "Select the display under the pointer. Press again for the whole desktop."),
            new("D", zh ? "精调位置和尺寸" : "Adjust position and size"),
            new("S", zh ? "另存为文件" : "Save as a file"),
            new("P", zh ? "贴到桌面" : "Pin to the desktop"),
            new("O", zh ? "在本机识别文字" : "Read text on this device")
        ];
        SelectionKeys.ItemsSource = selection;
        CanvasTitle.Text = zh ? "在截图标注画布上" : "On the capture annotation canvas";
        GuideRow[] canvas =
        [
            new("V", zh ? "切换到选择工具" : "Switch to the selection tool"),
            new(zh ? "空格" : "Space", zh ? "用文字或编号工具在可见区域中心放置标注" : "Place text or a step at the visible center with its tool"),
            new("Ctrl+Z", zh ? "撤销" : "Undo"),
            new("Ctrl+S", zh ? "保存标注后的截图" : "Save the annotated image"),
            new("Ctrl+T", zh ? "把标注后的截图贴到桌面" : "Pin the annotated image"),
            new("Ctrl+C", zh ? "复制标注后的截图" : "Copy the annotated image")
        ];
        CanvasKeys.ItemsSource = canvas;
        string? capture = saved.Shortcut?.ToString(), pin = saved.PinShortcut?.ToString();
        var shared = selection.Concat(canvas).Select(row => row.Gesture)
            .Where(key => key == capture || key == pin).ToArray();
        if (shared.Length == 0) return;
        string keys = string.Join(zh ? "、" : ", ", shared);
        GuideWarning.Text = zh
            ? $"{keys} 也用作全局快捷键，按下时可能优先触发全局操作。可在上方更换组合键。"
            : $"{keys} may trigger a global shortcut first. Change the global shortcuts above to avoid this.";
        GuideWarning.Visibility = Visibility.Visible;
    }

    private void GuideKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (!e.IsRepeat) CaptureGuide.IsExpanded = !CaptureGuide.IsExpanded;
        }
        else if (e.Key == Key.Escape && (CaptureGuide.IsExpanded || e.IsRepeat))
        {
            e.Handled = true;
            CaptureGuide.IsExpanded = false;
        }
    }
}
