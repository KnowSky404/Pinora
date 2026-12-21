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
    private readonly WrapPanel outputButtons = new();
    private readonly StackPanel leadingTool = new() { Margin = new Thickness(8, 0, 0, 0) };
    private readonly StackPanel wideTools = new() { Orientation = Orientation.Horizontal };
    private readonly Button moreButton = new() { Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, (Button Button, Action Execute)> secondaryActions = [];
    private readonly ToolbarLayout toolbarPreferences;
    private IReadOnlyList<string> rescue = [];
    private double expandedWidth;
    private DipRect toolbarBounds;
    internal ContextMenu MoreMenu { get; } = new();
    private DipRect Viewport => new(0, 0, ActualWidth, ActualHeight);
    private bool CaptureMenuOpen => MoreMenu.IsOpen || LoupeMenu.IsOpen;

    private Button BuildCaptureBar(bool showLoupe)
    {
        outputButtons.Children.Add(ActionButton(Ui.PinSelectedImageP, CaptureAction.Pin));
        outputButtons.Children.Add(ActionButton(Ui.SaveImageS, CaptureAction.Save));
        bool copyOnEnter = done == CaptureAction.Copy;
        var copy = ActionButton(copyOnEnter ? Ui.CopySelectedImageEnter : Ui.CopySelectedImageC, CaptureAction.Copy);
        outputButtons.Children.Add(copy);
        buttons.Children.Add(outputButtons);
        var annotate = ActionButton(copyOnEnter ? Ui.AnnotateE : Ui.AnnotateEnter, CaptureAction.Edit);
        buttons.Children.Add(annotate);
        buttons.Children.Add(leadingTool);
        AddSecondaryAction("ocr", Ui.ReadTextLocallyO, CaptureAction.Ocr);

        if (showLoupe) AddLoupeControls();
        AddSecondaryAction("quick-save", Ui.QuickSaveQ, CaptureAction.QuickSave);
        AddSecondaryAction("scan", Ui.ReadQRAndBarcodesOfflineB, CaptureAction.Scan);
        AddSecondaryAction("scroll", Ui.CaptureAScrollingWindowL, CaptureAction.Scroll);
        AddSecondaryAction("upload", Ui.ReviewBeforeUploadingToMicroBin, CaptureAction.Upload);
        ConfigureCommand(size, "\uE740", Ui.ExactPositionAndDimensionsG, "CaptureSize", ToggleSize);
        AddSecondary("size", size, ToggleSize);

        ConfigureCommand(moreButton, "\uE712", Ui.CaptureMoreActions, "CaptureMore",
            () => ShowCommands(moreButton, "CaptureMoreMenu", Ui.CaptureMoreActions, rescue));
        MoreMenu.PreviewKeyDown += MenuKeyDown;
        LoupeMenu.PreviewKeyDown += MenuKeyDown;
        ConfigureMenu(LoupeMenu, "CaptureMagnifierMenu", Ui.LoupeOptions);
        buttons.Children.Add(wideTools);
        buttons.Children.Add(moreButton);
        return copyOnEnter ? copy : annotate;
    }

    public void EnableHistory()
    {
        var history = new Button();
        Action replay = () => ToolRequested?.Invoke(Key.PageUp);
        ConfigureCommand(history, "\uE81C", Ui.CaptureReplayHistory, "CaptureHistory", replay);
        AddSecondary("history", history, replay);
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

    private void AddSecondaryAction(string id, string label, CaptureAction action)
    {
        var button = ActionButton(label, action);
        AddSecondary(id, button, () => Confirmed?.Invoke(action));
    }

    private void AddSecondary(string id, Button button, Action execute)
    {
        secondaryActions.Add(id, (button, execute));
        expandedWidth = 0;
    }

    private void PopulateCaptureBar()
    {
        bool history = secondaryActions.ContainsKey("history");
        var wide = toolbarPreferences.Project(ToolbarSurface.Capture, history: history);
        rescue = toolbarPreferences.Project(ToolbarSurface.Capture, compact: true, history: history).Rescue;
        leadingTool.Children.Clear();
        wideTools.Children.Clear();

        // Alpha's first optional slot precedes the fixed magnifier even in compact mode.
        leadingTool.Visibility = wide.Primary.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (wide.Primary.Count != 0)
            leadingTool.Children.Add(secondaryActions[wide.Primary[0]].Button);
        foreach (string id in wide.Primary.Skip(1))
            wideTools.Children.Add(secondaryActions[id].Button);

        foreach (var group in wide.Groups)
        {
            var trigger = new Button();
            string label = ToolbarLabels.Group(group.Id);
            string id = "CaptureGroup-" + group.Id;
            ConfigureCommand(trigger, ToolbarLabels.Glyph(group.Id), label, id,
                () => ShowCommands(trigger, id + "Menu", label, group.Children));
            wideTools.Children.Add(trigger);
        }
    }

    private void LayoutCaptureBar()
    {
        double frameWidth = toolbar.Padding.Left + toolbar.Padding.Right +
            toolbar.BorderThickness.Left + toolbar.BorderThickness.Right;
        if (expandedWidth == 0)
        {
            PopulateCaptureBar();
            wideTools.Visibility = Visibility.Visible;
            moreButton.Visibility = Visibility.Collapsed;
            outputButtons.MaxWidth = double.PositiveInfinity;
            buttons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            expandedWidth = Math.Ceiling(buttons.DesiredSize.Width + frameWidth) + 2;
        }

        bool compact = !CaptureChromeLayout.FitsExpanded(ActualWidth, expandedWidth);
        bool restoreFocus = compact ? wideTools.IsKeyboardFocusWithin : moreButton.IsKeyboardFocused;
        wideTools.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        moreButton.Visibility = compact && rescue.Count != 0 ? Visibility.Visible : Visibility.Collapsed;
        outputButtons.MaxWidth = Math.Max(0, ActualWidth - frameWidth);
        if (restoreFocus) defaultButton.Focus();
    }

    private void ShowCommands(Button anchor, string menuId, string label, IReadOnlyList<string> commands)
    {
        ConfigureMenu(MoreMenu, menuId, label);
        MoreMenu.Items.Clear();
        foreach (string id in commands)
        {
            var (button, execute) = secondaryActions[id];
            var icon = CommandIcon.Symbol(((TextBlock)button.Content).Text);
            var item = new MenuItem { Header = icon, MinHeight = 30, IsEnabled = button.IsEnabled };
            string name = button == size ? Ui.ExactPositionAndDimensionsG : AutomationProperties.GetName(button);
            string help = AutomationProperties.GetHelpText(button);
            // Keep rescue flat, but expose each command's category on hover and keyboard focus.
            if (anchor == moreButton)
                help = $"{ToolbarLabels.Group(ToolbarRegistry.Get(id).Group)} · {help}";
            CommandIcon.DescribeAction(item, name, help);
            AutomationProperties.SetAutomationId(item, AutomationProperties.GetAutomationId(button) + "MenuItem");
            item.Click += (_, _) => execute();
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
