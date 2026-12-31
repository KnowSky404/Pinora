using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ToolbarShortcutTests
{
    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    public Task CaptureKeysFollowTheActionAcrossGroupsAndOverflow(string locale, bool editOnEnter) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var area = new PixelRect(work.X, work.Y, 900, 420);
        var overlay = new OverlayWindow(area, new Whiteboard(area.Width, area.Height, false).Create(),
            preferences: new() { EditOnDone = editOnEnter, Loupe = new(Disabled: editOnEnter) });
        var actions = new List<CaptureAction>();
        overlay.Confirmed += actions.Add;
        try
        {
            overlay.ShowOnDisplay();
            overlay.Width = 900;
            Pump();
            overlay.ShowActions(area);
            Pump();
            var bar = Assert.Single(FindToolbars(overlay));
            var copy = ButtonById(bar, "CaptureCopy");
            CheckKey(copy, "C");
            Assert.Equal(editOnEnter ? Ui.CopySelectedImageC : Ui.CopySelectedImageEnter, AutomationProperties.GetName(copy));
            CheckKey(ButtonById(bar, "CaptureCancel"), "Esc");
            CheckKey(ButtonById(bar, "CaptureToolsToggle"), "E");
            CheckKey(ButtonById(bar, "CapturePin"), "P");
            CheckKey(ButtonById(bar, "CaptureUndo"), "");
            CheckKey(ButtonById(bar, "CaptureRedo"), "");
            CheckKey(ButtonById(bar, "CaptureMagnifier"), editOnEnter ? "" : "M");
            Open(bar, "CaptureGroup-drawing", overlay.MoreMenu);
            var select = CheckItem(overlay.MoreMenu, "CaptureToolSelect", "");
            Assert.DoesNotContain("(V)", AutomationProperties.GetName(select));
            CheckItem(overlay.MoreMenu, "CaptureAnnotate", "E");
            Open(bar, "CaptureGroup-more", overlay.MoreMenu);
            var history = CheckItem(overlay.MoreMenu, "CaptureHistory", "");
            Assert.False(history.IsEnabled);
            Assert.DoesNotContain("Page Up", AutomationProperties.GetName(history));
            Assert.Contains(Ui.Chinese ? "暂无可用记录" : "No history available", AutomationProperties.GetHelpText(history));
            Open(bar, "CaptureGroup-file", overlay.MoreMenu);
            CheckItem(overlay.MoreMenu, "CaptureSave", "S");
            CheckItem(overlay.MoreMenu, "CaptureQuickSave", "Q");
            CheckItem(overlay.MoreMenu, "CaptureUpload", "");
            ToolbarVisualTests.SaveMenuSample(overlay.MoreMenu, $"capture-file-{locale}");
            overlay.MoreMenu.IsOpen = false;
            overlay.EnableHistory();
            overlay.Width = 290;
            Pump();
            Assert.Same(copy, ButtonById(bar, "CaptureCopy"));
            CheckKey(copy, "C");
            Open(bar, "CaptureMore", overlay.MoreMenu);
            Assert.Equal(Ui.Chinese ? "区域填充" : "Area brush",
                CheckItem(overlay.MoreMenu, "CaptureToolAreaBrush", "").Header);
            CheckItem(overlay.MoreMenu, "CaptureAnnotate", "E");
            CheckItem(overlay.MoreMenu, "CapturePin", "P");
            CheckItem(overlay.MoreMenu, "CaptureSave", "S");
            CheckItem(overlay.MoreMenu, "CaptureQuickSave", "Q");
            CheckItem(overlay.MoreMenu, "CaptureOcr", "O");
            CheckItem(overlay.MoreMenu, "CaptureScan", "B");
            CheckItem(overlay.MoreMenu, "CaptureScroll", "L");
            CheckItem(overlay.MoreMenu, "CaptureSize", "D");
            CheckItem(overlay.MoreMenu, "CaptureUpload", "");
            var enabled = CheckItem(overlay.MoreMenu, "CaptureHistory", "Page Up");
            Assert.True(enabled.IsEnabled);
            Assert.Contains(Ui.CaptureReplayHistory, AutomationProperties.GetHelpText(enabled));
            ToolbarVisualTests.SaveMenuSample(overlay.MoreMenu, $"capture-more-{locale}");
            Assert.Empty(actions);
        }
        finally { overlay.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", false, false)]
    [InlineData("en-US", true, false)]
    [InlineData("zh-CN", true, true)]
    public Task EditorKeysDoNotInheritCaptureShortcuts(string locale, bool inline, bool pin) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        int outputs = 0;
        var editor = new EditorWindow(new Whiteboard(200, 140, false).Create(),
            (_, _, _) => { outputs++; return Task.FromResult(false); });
        var host = inline ? new Window { Content = editor.InlineTools(pin) } : editor;
        try
        {
            host.Width = 900;
            host.Show();
            editor.FitToolbar(900);
            host.UpdateLayout();
            var bar = editor.Commands;
            CheckKey(editor.CopyCommand, "Ctrl+C");
            CheckKey(editor.PinCommand, "Ctrl+T");
            CheckKey(editor.Undo, "Ctrl+Z");
            CheckKey(editor.Redo, "Ctrl+Y");
            CheckKey(editor.CancelCommand, "");
            CheckKey(ButtonById(bar, "AnnotationAction-tools-toggle"), "E");
            CheckKey(editor.ToolButton(MarkTool.Select), "V");
            CheckKey(editor.ExportButton, "");
            Assert.Equal(!pin, editor.ExportButton.IsEnabled);
            Open(bar, "AnnotationGroup-drawing", editor.AnnotationMenu);
            var select = CheckItem(editor.AnnotationMenu, "AnnotationToolSelect", "V");
            Assert.Equal(inline ? $"{Ui.Select}\n{Ui.PickMark}" : Ui.Select, AutomationProperties.GetHelpText(select));
            CheckItem(editor.AnnotationMenu, "AnnotationAction-annotate", "");
            CheckItem(editor.AnnotationMenu, "AnnotationToolPolyline", "");
            Open(bar, "AnnotationGroup-file", editor.AnnotationMenu);
            CheckItem(editor.AnnotationMenu, "AnnotationAction-save", "Ctrl+S");
            CheckItem(editor.AnnotationMenu, "AnnotationAction-quick-save", "Ctrl+Shift+S");
            CheckItem(editor.AnnotationMenu, "AnnotationAction-upload", "");
            if (!pin) ToolbarVisualTests.SaveMenuSample(editor.AnnotationMenu, $"editor-file-{locale}");
            editor.AnnotationMenu.IsOpen = false;
            Pump();
            host.Width = 290;
            host.UpdateLayout();
            if (inline) Assert.InRange(host.ActualWidth, 289, 291);
            editor.FitToolbar(210);
            host.UpdateLayout();
            if (pin) CheckKey(ButtonById(bar, "AnnotationApplyToPin"), "Ctrl+T");
            Open(bar, "AnnotationGroup-rescue", editor.AnnotationMenu);
            Assert.Equal(Ui.Chinese ? "区域填充" : "Area brush",
                CheckItem(editor.AnnotationMenu, "AnnotationToolAreaBrush", "").Header);
            CheckItem(editor.AnnotationMenu, "AnnotationAction-undo", "Ctrl+Z");
            CheckItem(editor.AnnotationMenu, "AnnotationAction-redo", "Ctrl+Y");
            CheckItem(editor.AnnotationMenu, "AnnotationAction-save", "Ctrl+S");
            CheckItem(editor.AnnotationMenu, "AnnotationAction-quick-save", "Ctrl+Shift+S");
            CheckItem(editor.AnnotationMenu, "AnnotationToolSelect", "V");
            var apply = CheckItem(editor.AnnotationMenu, "AnnotationAction-pin", "Ctrl+T");
            if (pin) Assert.Equal(Ui.Chinese ? "应用到当前贴图" : "Apply to pin", apply.Header);
            foreach (string id in new[] { "ocr", "scan", "upload", "history", "size", "scroll", "options" })
                CheckItem(editor.AnnotationMenu, "AnnotationAction-" + id, "");
            ToolbarVisualTests.SaveMenuSample(editor.AnnotationMenu, pin ? $"pin-more-{locale}" : $"editor-more-{locale}");
            Assert.Equal(0, outputs);
        }
        finally
        {
            editor.Close();
            if (host != editor) host.Close();
        }
    });

    [Theory]
    [InlineData("zh-CN", false, false)]
    [InlineData("en-US", false, false)]
    [InlineData("zh-CN", true, false)]
    [InlineData("en-US", true, false)]
    [InlineData("zh-CN", true, true)]
    [InlineData("en-US", true, true)]
    public Task GlobalBindingsAreOmittedFromButtonsGroupsAndPinReplacement(string locale, bool inline, bool pin) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var preferences = pin
            ? new CapturePreferences(null, CustomShortcut: "Shift+Control+KeyS", PinBinding: "Ctrl+KeyT")
            : new CapturePreferences(null, CustomShortcut: "Control+KeyC", PinBinding: "Ctrl+KeyS");
        int outputs = 0;
        var editor = new EditorWindow(new Whiteboard(200, 140, false).Create(),
            (_, _, _) => { outputs++; return Task.FromResult(false); }, preferences);
        var host = inline ? new Window { Content = editor.InlineTools(pin) } : editor;
        try
        {
            host.Width = 900;
            host.Show();
            editor.FitToolbar(900);
            host.UpdateLayout();
            string copy = pin ? "Ctrl+C" : "";
            string save = pin ? "Ctrl+S" : "";
            string quick = pin ? "" : "Ctrl+Shift+S";
            string apply = pin ? "" : "Ctrl+T";
            string applyLabel = pin ? (Ui.Chinese ? "应用到当前贴图 (Enter)" : "Apply to pin (Enter)") : $"{Ui.Pin} (Ctrl+T)";
            Assert.Equal(copy, editor.DisplayShortcut("copy"));
            Assert.Equal(save, editor.DisplayShortcut("save"));
            string copyLabel = pin ? $"{Ui.Copy} (Ctrl+C)" : inline
                ? (Ui.Chinese ? "完成并复制 (Enter)" : "Done and copy (Enter)") : Ui.Copy;
            CheckLabel(editor.CopyCommand, copy, copyLabel);
            CheckLabel(editor.SaveCommand, save, pin ? $"{Ui.SaveDialog} (Ctrl+S)" : Ui.SaveDialog);
            CheckLabel(editor.QuickSaveCommand, quick, pin ? Ui.QuickSaveToConfiguredFolder :
                $"{Ui.QuickSaveToConfiguredFolder} (Ctrl+Shift+S)");
            CheckLabel(editor.PinCommand, apply, applyLabel);
            Assert.True(editor.CopyCommand.IsEnabled && editor.SaveCommand.IsEnabled &&
                editor.QuickSaveCommand.IsEnabled && editor.PinCommand.IsEnabled);
            var menu = editor.AnnotationMenu;
            Open(editor.Commands, "AnnotationGroup-file", menu);
            CheckMenuHint(menu, editor.SaveCommand, "save", save, false);
            CheckMenuHint(menu, editor.QuickSaveCommand, "quick-save", quick, false);
            menu.IsOpen = false;
            Pump();
            editor.FitToolbar(210);
            host.UpdateLayout();
            CheckLabel(editor.CopyCommand, copy, copyLabel);
            if (pin) CheckLabel(ButtonById(editor.Commands, "AnnotationApplyToPin"), apply, applyLabel);
            Open(editor.Commands, "AnnotationGroup-rescue", menu);
            CheckMenuHint(menu, editor.SaveCommand, "save", save, true);
            CheckMenuHint(menu, editor.QuickSaveCommand, "quick-save", quick, true);
            CheckMenuHint(menu, editor.PinCommand, "pin", apply, true);
            Assert.Equal(0, outputs);
        }
        finally
        {
            editor.Close();
            if (host != editor) host.Close();
        }
    });

    [Theory]
    [InlineData("Ctrl+KeyZ", "Ctrl+KeyY", "", "Ctrl+Shift+Z")]
    [InlineData("Ctrl+Shift+KeyZ", "Ctrl+Alt+KeyY", "Ctrl+Z", "Ctrl+Y")]
    [InlineData("Ctrl+KeyY", "Ctrl+Shift+KeyZ", "Ctrl+Z", "")]
    [InlineData(null, null, "Ctrl+Z", "Ctrl+Y / Ctrl+Shift+Z")]
    public Task RedoUsesTheFirstAvailableBinding(string? capture, string? pin, string undo, string redo) =>
        StaThread.Run(() =>
        {
            var preferences = new CapturePreferences(null, CustomShortcut: capture, PinBinding: pin);
            var editor = new EditorWindow(new Whiteboard(200, 140, false).Create(),
                (_, _, _) => Task.FromResult(false), preferences);
            try
            {
                editor.Show();
                editor.FitToolbar(210);
                editor.UpdateLayout();
                string primary = redo.Split(' ')[0];
                CheckLabel(editor.Undo, undo, undo == "" ? Ui.Undo : $"{Ui.Undo} ({undo})");
                CheckLabel(editor.Redo, primary, redo == "" ? Ui.Redo : $"{Ui.Redo} ({redo})");
                Assert.False(editor.Undo.IsEnabled || editor.Redo.IsEnabled);
                Open(editor.Commands, "AnnotationGroup-rescue", editor.AnnotationMenu);
                CheckMenuHint(editor.AnnotationMenu, editor.Undo, "undo", undo, true);
                CheckMenuHint(editor.AnnotationMenu, editor.Redo, "redo", primary, true);
            }
            finally { editor.Close(); }
        });

    [Theory]
    [InlineData("zh-CN", "Ctrl+KeyD", null, false)]
    [InlineData("en-US", null, "Control+KeyD", false)]
    [InlineData("zh-CN", "Ctrl+Shift+KeyD", null, true)]
    [InlineData("en-US", null, null, true)]
    public Task DuplicateKeyMatchesBothSelectionHints(string locale, string? capture, string? pin, bool available) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            var preferences = new CapturePreferences(null, CustomShortcut: capture, PinBinding: pin);
            var editor = new EditorWindow(new Whiteboard(200, 140, false).Create(),
                (_, _, _) => throw new InvalidOperationException(), preferences);
            try
            {
                editor.Show();
                editor.ToolButton(MarkTool.Select).IsChecked = true;
                string help = available ? Ui.EditMark : Ui.Chinese
                    ? "空格轮选文字和编号，方向键微调，Enter 应用，Esc 取消选择，Delete 删除。"
                    : "Space cycles through text and steps. Arrow keys to move, Enter to apply, Esc to deselect, Delete to remove.";
                Assert.True(editor.SelectionHint.IsVisible);
                Assert.Equal(help, editor.SelectionHint.ToolTip);
                Assert.Equal(help, AutomationProperties.GetHelpText(editor.SelectionHint));

                var line = editor.Layer.Create(MarkTool.Line, [new(20, 40), new(100, 40)], Brushes.Red, 3, "");
                editor.Layer.Add(line.Tool, line);
                editor.SelectAt(new(60, 40));
                Assert.True(editor.SelectionBar.IsVisible && editor.DuplicateMark.IsEnabled);
                Assert.Equal(help, editor.SelectionBar.ToolTip);
                Assert.Equal(help, AutomationProperties.GetHelpText(editor.SelectionBar));
                string label = Ui.Chinese ? "创建标注副本" : "Duplicate annotation";
                CheckLabel(editor.DuplicateMark, available ? "Ctrl+D" : "", available ? $"{label} (Ctrl+D)" : label);
                editor.DuplicateMark.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.NotNull(editor.Layer.Hit(new(72, 52), 2));
                Assert.Same(line, editor.Layer.Hit(new(60, 40), 2));
            }
            finally { editor.Close(); }
        });

    private static void CheckLabel(Button button, string key, string label)
    {
        CheckKey(button, key);
        Assert.Equal(label, AutomationProperties.GetName(button));
        Assert.Equal(label, AutomationProperties.GetHelpText(button));
        Assert.Equal(label, button.ToolTip);
    }

    private static void CheckMenuHint(ContextMenu menu, Button button, string id, string key, bool compact)
    {
        var item = CheckItem(menu, "AnnotationAction-" + id, key);
        string prefix = compact ? ToolbarLabels.Group(ToolbarRegistry.Get(id).Group) + " · " : "";
        Assert.Equal(button.IsEnabled, item.IsEnabled);
        Assert.Equal(prefix + AutomationProperties.GetHelpText(button), AutomationProperties.GetHelpText(item));
        Assert.Equal(AutomationProperties.GetHelpText(item), item.ToolTip);
    }

    private static void CheckKey(UIElement control, string key)
    {
        Assert.Equal(key, AutomationProperties.GetAcceleratorKey(control));
        var peer = Assert.IsAssignableFrom<AutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(control));
        Assert.Equal(key, peer.GetAcceleratorKey());
    }

    private static MenuItem CheckItem(ContextMenu menu, string id, string key)
    {
        var item = menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == id + "MenuItem");
        CheckKey(item, key);
        Assert.Equal(key, item.InputGestureText);
        var header = Assert.IsType<string>(item.Header);
        Assert.DoesNotContain($"({key})", header);
        Assert.EndsWith(header, AutomationProperties.GetName(item));
        return item;
    }

    private static void Open(ToolbarStrip bar, string id, ContextMenu menu)
    {
        menu.IsOpen = false;
        Pump();
        var button = ButtonById(bar, id);
        CheckKey(button, "");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.True(menu.IsOpen);
    }

    private static Button ButtonById(ToolbarStrip bar, string id) =>
        bar.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);

    private static IEnumerable<ToolbarStrip> FindToolbars(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ToolbarStrip bar) yield return bar;
            else foreach (var nested in FindToolbars(child)) yield return nested;
        }
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
