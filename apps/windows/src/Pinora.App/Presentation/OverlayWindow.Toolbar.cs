using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed partial class OverlayWindow
{
    internal event Action<MarkTool>? DrawingRequested;
    private readonly Dictionary<string, Button> captureActions = [];
    private readonly ToolbarLayout toolbarPreferences;
    private bool compactBar;
    private double expandedWidth;
    private DipRect toolbarBounds;
    internal ContextMenu MoreMenu { get; } = new();
    private DipRect Viewport => new(0, 0, ActualWidth, ActualHeight);
    private bool CaptureMenuOpen => MoreMenu.IsOpen || LoupeMenu.IsOpen;

    private Button BuildCaptureBar(bool showLoupe)
    {
        bool copyOnEnter = done == CaptureAction.Copy;
        buttons.Focusable = !copyOnEnter;
        KeyboardNavigation.SetIsTabStop(buttons, false);
        AutomationProperties.SetName(buttons, copyOnEnter ? Ui.CopySelectedImageEnter : Ui.AnnotateEnter);
        var cancel = new Button();
        ConfigureCommand(cancel, "\uE711", $"{Ui.Cancel} (Esc)", "CaptureCancel", () => Cancelled?.Invoke());
        captureActions.Add("cancel", cancel);
        var tools = new Button();
        ConfigureCommand(tools, "\uE70D", Ui.Chinese ? "开始标注 (E)" : "Start annotating (E)",
            "CaptureToolsToggle", () => Confirmed?.Invoke(CaptureAction.Edit));
        captureActions.Add("tools-toggle", tools);
        string editing = Ui.Chinese ? "开始标注后可用" : "Available while annotating";
        captureActions.Add("undo", ToolbarLabels.Unavailable("undo", "\uE7A7", "CaptureUndo", editing));
        captureActions.Add("redo", ToolbarLabels.Unavailable("redo", "\uE7A6", "CaptureRedo", editing));
        captureActions.Add("options", ToolbarLabels.Unavailable("options", "\uE713", "CaptureOptions", editing));
        captureActions.Add("output-options", ToolbarLabels.Unavailable("output-options", "\uE790", "CaptureOutputOptions", editing));
        captureActions.Add("history", ToolbarLabels.Unavailable("history", "\uE81C", "CaptureHistory",
            Ui.Chinese ? "暂无可用记录" : "No history available"));
        captureActions.Add("pin", ActionButton(Ui.PinSelectedImageP, CaptureAction.Pin));
        captureActions.Add("save", ActionButton(Ui.SaveImageS, CaptureAction.Save));
        captureActions.Add("copy", ActionButton(copyOnEnter ? Ui.CopySelectedImageEnter : Ui.CopySelectedImageC, CaptureAction.Copy));
        captureActions.Add("annotate", ActionButton(copyOnEnter ? Ui.AnnotateE : Ui.AnnotateEnter, CaptureAction.Edit));
        captureActions.Add("ocr", ActionButton(Ui.ReadTextLocallyO, CaptureAction.Ocr));
        captureActions.Add("quick-save", ActionButton(Ui.QuickSaveQ, CaptureAction.QuickSave));
        captureActions.Add("scan", ActionButton(Ui.ReadQRAndBarcodesOfflineB, CaptureAction.Scan));
        captureActions.Add("scroll", ActionButton(Ui.CaptureAScrollingWindowL, CaptureAction.Scroll));
        captureActions.Add("upload", ActionButton(Ui.ReviewBeforeUploadingToMicroBin, CaptureAction.Upload));
        ConfigureCommand(size, "\uE740", Ui.ExactPositionAndDimensionsG, "CaptureSize", ToggleSize);
        captureActions.Add("size", size);
        if (showLoupe)
        {
            AddLoupeControls();
            captureActions.Add("magnifier", loupeButton);
        }
        else captureActions.Add("magnifier", ToolbarLabels.Unavailable("magnifier", "\uE721", "CaptureMagnifier",
            Ui.Chinese ? "已在设置中关闭" : "Disabled in settings"));
        foreach (var command in ToolbarRegistry.Commands.Where(c => c.IsDrawing))
        {
            var tool = Enum.Parse<MarkTool>(ToolbarRegistry.DrawingName(command.Id));
            var button = new Button();
            ConfigureCommand(button, "\uE70F", ToolbarLabels.Command(command.Id), $"CaptureTool{tool}",
                () => DrawingRequested?.Invoke(tool));
            button.Content = CommandIcon.DrawingSymbol(command.Id);
            captureActions.Add(command.Id, button);
        }
        // Enter depends on the completion preference and focus. Advertise the fixed key.
        foreach (var (id, button) in captureActions)
            AutomationProperties.SetAcceleratorKey(button, id switch
            {
                "cancel" => "Esc",
                "tools-toggle" or "annotate" => "E",
                "copy" => "C",
                "pin" => "P",
                "save" => "S",
                "quick-save" => "Q",
                "ocr" => "O",
                "scan" => "B",
                "scroll" => "L",
                "size" => "D",
                "magnifier" when showLoupe => "M",
                _ => ""
            });
        MoreMenu.PreviewKeyDown += MenuKeyDown;
        LoupeMenu.PreviewKeyDown += MenuKeyDown;
        ConfigureMenu(LoupeMenu, "CaptureMagnifierMenu", Ui.LoupeOptions);
        CommandIcon.MakePrimary(captureActions["copy"]);
        return captureActions[copyOnEnter ? "copy" : "annotate"];
    }

    public void EnableHistory()
    {
        var history = new Button();
        ConfigureCommand(history, "\uE81C", Ui.CaptureReplayHistory, "CaptureHistory",
            () => ToolRequested?.Invoke(Key.PageUp));
        AutomationProperties.SetAcceleratorKey(history, "Page Up");
        captureActions["history"] = history;
        expandedWidth = 0;
    }

    private static void ConfigureCommand(Button button, string icon, string name, string id, Action execute)
    {
        CommandIcon.ApplyAction(button, icon, name);
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => execute();
    }

    private Button ActionButton(string accessibleName, CaptureAction action)
    {
        var (glyph, id) = action switch
        {
            CaptureAction.Copy => ("\uE8C8", "CaptureCopy"),
            CaptureAction.Edit => ("\uE70F", "CaptureAnnotate"),
            CaptureAction.Save => ("\uE74E", "CaptureSave"),
            CaptureAction.QuickSave => ("\uE896", "CaptureQuickSave"),
            CaptureAction.Ocr => ("\uE8D2", "CaptureOcr"),
            CaptureAction.Scan => ("\uE8FE", "CaptureScan"),
            CaptureAction.Scroll => ("\uE74B", "CaptureScroll"),
            CaptureAction.Pin => ("\uE718", "CapturePin"),
            CaptureAction.Upload => ("\uE898", "CaptureUpload"),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var button = new Button();
        ConfigureCommand(button, glyph, accessibleName, id, () => Confirmed?.Invoke(action));
        return button;
    }

    private void PopulateCaptureBar(bool compact)
    {
        var view = toolbarPreferences.Project(compact);
        buttons.Children.Clear();
        compactBar = compact;
        foreach (var id in view.Row)
        {
            if (captureActions.TryGetValue(id, out var action))
            {
                buttons.Children.Add(action);
                continue;
            }
            var trigger = new Button();
            bool rescue = id == "rescue";
            string label = rescue ? Ui.CaptureMoreActions : ToolbarLabels.Group(id);
            string automationId = rescue ? "CaptureMore" : "CaptureGroup-" + id;
            var groups = rescue ? view.Groups : view.Groups.Where(g => g.Id == id).ToArray();
            string glyph = ToolbarLabels.Glyph(id);
            ConfigureCommand(trigger, glyph, label, automationId,
                () => ShowCommands(trigger, automationId + "Menu", label, groups));
            trigger.Content = CommandIcon.MenuSymbol(glyph);
            buttons.Children.Add(trigger);
        }
        buttons.GroupCommands(view.Row);
    }

    private void LayoutCaptureBar()
    {
        bool restoreFocus = buttons.IsKeyboardFocusWithin;
        if (expandedWidth == 0)
        {
            PopulateCaptureBar(false);
            buttons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double frameWidth = toolbar.Padding.Left + toolbar.Padding.Right +
                toolbar.BorderThickness.Left + toolbar.BorderThickness.Right;
            expandedWidth = Math.Ceiling(buttons.DesiredSize.Width + frameWidth) + 2;
        }
        bool compact = !CaptureChromeLayout.FitsExpanded(ActualWidth, expandedWidth);
        if (compact == compactBar) return;
        PopulateCaptureBar(compact);
        if (restoreFocus) DefaultTarget.Focus();
    }

    private void ShowCommands(Button anchor, string menuId, string label, IReadOnlyList<ToolbarGroup> groups)
    {
        ConfigureMenu(MoreMenu, menuId, label);
        MoreMenu.Items.Clear();
        foreach (var group in groups)
        foreach (string id in group.Children)
        {
            var button = captureActions[id];
            string title = button == size ? Ui.ExactPositionAndDimensionsG : AutomationProperties.GetName(button);
            string prefix = compactBar ? ToolbarLabels.Group(group.Id) + " · " : "";
            var item = CommandIcon.ActionItem(button, id, title, prefix);
            item.Click += (_, _) =>
            {
                if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            MoreMenu.Items.Add(item);
        }
        OpenCaptureMenu(MoreMenu, anchor);
    }

    private void MenuKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.None) CaptureEscape(e.IsRepeat);
        }
        else if ((e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None) && e.Key is Key.Enter or Key.Space)
            e.Handled = true;
    }

    internal void CaptureEscape(bool repeat)
    {
        ContextMenu? menu = LoupeMenu.IsOpen ? LoupeMenu : MoreMenu.IsOpen ? MoreMenu : null;
        var parent = menu?.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsSubmenuOpen);
        switch (CaptureKeyboard.Escape(repeat, menu != null, parent != null))
        {
            case CaptureEscapeAction.CloseSubmenu when parent != null:
                parent.IsSubmenuOpen = false;
                parent.Focus();
                break;
            case CaptureEscapeAction.CloseMenu when menu != null:
                var anchor = menu.PlacementTarget;
                menu.IsOpen = false;
                anchor?.Focus();
                break;
            case CaptureEscapeAction.CancelCapture:
                Cancelled?.Invoke();
                break;
        }
    }

    private static void ConfigureMenu(ContextMenu menu, string id, string name)
    {
        menu.Placement = PlacementMode.Custom;
        AutomationProperties.SetAutomationId(menu, id);
        AutomationProperties.SetName(menu, name);
    }

    private void OpenCaptureMenu(ContextMenu menu, Button anchor)
    {
        menu.PlacementTarget = anchor;
        menu.MaxWidth = ActualWidth;
        menu.MaxHeight = CaptureChromeLayout.PopupMaxHeight(Viewport, toolbarBounds,
            surface.LabelBounds(VisualTreeHelper.GetDpi(this)));
        menu.CustomPopupPlacementCallback = (popup, _, _) =>
        {
            // WPF evaluates this callback in device pixels relative to the placement target.
            var dpi = VisualTreeHelper.GetDpi(this);
            var position = anchor.TranslatePoint(new Point(), actions);
            DipRect placed = CaptureChromeLayout.Popup(Viewport,
                new DipRect(0, 0, popup.Width / dpi.DpiScaleX, popup.Height / dpi.DpiScaleY),
                new DipRect(position.X, position.Y, anchor.ActualWidth, anchor.ActualHeight),
                toolbarBounds, surface.LabelBounds(dpi));
            var offset = new Point((placed.X - position.X) * dpi.DpiScaleX, (placed.Y - position.Y) * dpi.DpiScaleY);
            return [new CustomPopupPlacement(offset, PopupPrimaryAxis.None)];
        };
        // ContextMenu captures the current focus and restores it when dismissing the menu.
        anchor.Focus();
        menu.IsOpen = true;
    }

    private void CloseCaptureMenus()
    {
        if (MoreMenu.IsOpen) MoreMenu.IsOpen = false;
        if (LoupeMenu.IsOpen) LoupeMenu.IsOpen = false;
    }
}
