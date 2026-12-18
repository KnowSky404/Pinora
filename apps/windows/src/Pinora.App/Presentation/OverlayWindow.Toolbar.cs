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
    private readonly StackPanel wideTools = new() { Orientation = Orientation.Horizontal };
    private readonly Button moreButton = new() { Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, (Button Button, Func<MenuItem> MakeMenuItem)> secondaryActions = [];
    private readonly CaptureToolbarPreferences toolbarPreferences;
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
        buttons.Children.Add(CommandIcon.StartGroup(ActionButton(Ui.ReadTextLocallyO, CaptureAction.Ocr)));

        if (showLoupe) AddLoupeControls();
        AddSecondaryAction("quick-save", Ui.QuickSaveQ, CaptureAction.QuickSave);
        AddSecondaryAction("scan", Ui.ReadQRAndBarcodesOfflineB, CaptureAction.Scan);
        AddSecondaryAction("scroll", Ui.CaptureAScrollingWindowL, CaptureAction.Scroll);
        AddSecondaryAction("upload", Ui.ReviewBeforeUploadingToMicroBin, CaptureAction.Upload);
        ConfigureCommand(size, "\uE740", Ui.ExactPositionAndDimensionsG, "CaptureSize", ToggleSize);
        AddSecondary("size", size, ToggleSize, Ui.ExactPositionAndDimensionsG);

        ConfigureCommand(moreButton, "\uE712", Ui.CaptureMoreActions, "CaptureMore", ShowMore);
        ConfigureMenu(MoreMenu, "CaptureMoreMenu", Ui.CaptureMoreActions);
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

    private void AddSecondary(string id, Button button, Action execute, string? name = null)
    {
        secondaryActions.Add(id, (button, () =>
        {
            var item = OverflowItem(button, name);
            item.Click += (_, _) => execute();
            return item;
        }));
        wideTools.Children.Clear();
        foreach (var key in toolbarPreferences.OrderedActions())
            if (!toolbarPreferences.IsOverflowOnly(key) && secondaryActions.TryGetValue(key, out var action))
                wideTools.Children.Add(action.Button);
        expandedWidth = 0;
    }

    private bool HasPersistentMore => secondaryActions.Keys.Any(toolbarPreferences.IsOverflowOnly);

    private static MenuItem OverflowItem(Button button, string? name = null, string? glyph = null)
    {
        var icon = CommandIcon.Symbol(glyph ?? ((TextBlock)button.Content).Text);
        var item = new MenuItem { Header = icon, MinHeight = 30 };
        CommandIcon.DescribeAction(item, name ?? AutomationProperties.GetName(button),
            AutomationProperties.GetHelpText(button));
        AutomationProperties.SetAutomationId(item, AutomationProperties.GetAutomationId(button) + "MenuItem");
        return item;
    }

    private void LayoutCaptureBar()
    {
        double frameWidth = toolbar.Padding.Left + toolbar.Padding.Right +
            toolbar.BorderThickness.Left + toolbar.BorderThickness.Right;
        if (expandedWidth == 0)
        {
            wideTools.Visibility = Visibility.Visible;
            moreButton.Visibility = HasPersistentMore ? Visibility.Visible : Visibility.Collapsed;
            outputButtons.MaxWidth = double.PositiveInfinity;
            buttons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            expandedWidth = Math.Ceiling(buttons.DesiredSize.Width + frameWidth) + 2;
        }

        bool compact = !CaptureChromeLayout.FitsExpanded(ActualWidth, expandedWidth);
        wideTools.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        moreButton.Visibility = compact || HasPersistentMore ? Visibility.Visible : Visibility.Collapsed;
        outputButtons.MaxWidth = Math.Max(0, ActualWidth - frameWidth);
    }

    private void ShowMore()
    {
        MoreMenu.Items.Clear();
        foreach (var id in toolbarPreferences.OrderedActions())
            if ((wideTools.Visibility != Visibility.Visible || toolbarPreferences.IsOverflowOnly(id)) &&
                secondaryActions.TryGetValue(id, out var action))
                MoreMenu.Items.Add(action.MakeMenuItem());
        OpenCaptureMenu(MoreMenu, moreButton);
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
