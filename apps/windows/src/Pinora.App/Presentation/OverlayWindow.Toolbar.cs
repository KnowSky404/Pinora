using System;
using System.Collections.Generic;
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
    private readonly List<Func<MenuItem>> overflowItems = [];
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
        var copy = ActionButton(copyOnEnter ? Ui.CopySelectedImageEnter : Ui.CopySelectedImageC, CaptureAction.Copy,
            Caption(Ui.Copy, copyOnEnter), copyOnEnter);
        outputButtons.Children.Add(copy);
        buttons.Children.Add(outputButtons);
        var annotate = ActionButton(copyOnEnter ? Ui.AnnotateE : Ui.AnnotateEnter, CaptureAction.Edit,
            Caption(Ui.Annotate, !copyOnEnter), !copyOnEnter);
        buttons.Children.Add(annotate);
        buttons.Children.Add(CommandIcon.StartGroup(ActionButton(Ui.ReadTextLocallyO, CaptureAction.Ocr)));

        if (showLoupe) AddLoupeControls();
        AddSecondaryAction(Ui.QuickSaveQ, CaptureAction.QuickSave);
        AddSecondaryAction(Ui.ReadQRAndBarcodesOfflineB, CaptureAction.Scan);
        AddSecondaryAction(Ui.CaptureAScrollingWindowL, CaptureAction.Scroll);
        AddSecondaryAction(Ui.ReviewBeforeUploadingToMicroBin, CaptureAction.Upload);
        ConfigureCommand(size, "\uE740", Ui.ExactPositionAndDimensionsG, "CaptureSize", ToggleSize);
        AddSecondary(size, ToggleSize, Ui.ExactPositionAndDimensionsG);

        ConfigureCommand(moreButton, "\uE712", Ui.CaptureMoreActions, "CaptureMore", ShowMore);
        AddCaption(moreButton, Ui.CaptureMore);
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
        AddSecondary(history, replay);
    }

    private static string Caption(string action, bool isDefault) => isDefault ? $"{action} · Enter" : action;

    private static void AddCaption(Button button, string caption)
    {
        var icon = (TextBlock)button.Content;
        button.Content = null;
        button.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { icon, new TextBlock { Text = caption, Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center } }
        };
        button.Width = double.NaN;
        button.Padding = new Thickness(7, 0, 7, 0);
    }

    private static void ConfigureCommand(Button button, string icon, string name, string id, Action execute)
    {
        CommandIcon.Apply(button, icon, name);
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => execute();
    }

    private Button ActionButton(string accessibleName, CaptureAction action, string? caption = null, bool primary = false)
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
        if (caption != null) AddCaption(button, caption);
        if (primary)
        {
            CommandIcon.MakePrimary(button);
            button.Margin = new Thickness(1);
        }
        return button;
    }

    private void AddSecondaryAction(string label, CaptureAction action)
    {
        var button = ActionButton(label, action);
        AddSecondary(button, () => Confirmed?.Invoke(action));
    }

    private void AddSecondary(Button button, Action execute, string? heading = null)
    {
        wideTools.Children.Add(button);
        overflowItems.Add(() =>
        {
            var item = OverflowItem(button, heading);
            item.Click += (_, _) => execute();
            return item;
        });
        expandedWidth = 0;
    }

    private static MenuItem OverflowItem(Button button, string? heading = null)
    {
        string name = AutomationProperties.GetName(button);
        heading ??= name;
        var item = new MenuItem { Header = new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap } };
        AutomationProperties.SetName(item, heading);
        if (name != heading) AutomationProperties.SetHelpText(item, name);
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
            moreButton.Visibility = Visibility.Collapsed;
            outputButtons.MaxWidth = double.PositiveInfinity;
            buttons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            expandedWidth = Math.Ceiling(buttons.DesiredSize.Width + frameWidth) + 2;
        }

        bool compact = !CaptureChromeLayout.FitsExpanded(ActualWidth, expandedWidth);
        wideTools.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        moreButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        outputButtons.MaxWidth = Math.Max(0, ActualWidth - frameWidth);
    }

    private void ShowMore()
    {
        MoreMenu.Items.Clear();
        foreach (var create in overflowItems) MoreMenu.Items.Add(create());
        OpenCaptureMenu(MoreMenu, moreButton);
    }

    private void ConfigureMenu(ContextMenu menu, string id, string name)
    {
        menu.Placement = PlacementMode.Custom;
        AutomationProperties.SetAutomationId(menu, id);
        AutomationProperties.SetName(menu, name);
        menu.Closed += (_, _) =>
        {
            if (!EditingSize && inlineEditor == null && actions.IsVisible && IsActive &&
                menu.PlacementTarget is Button { IsVisible: true } anchor)
                anchor.Focus();
        };
    }

    private void OpenCaptureMenu(ContextMenu menu, Button anchor)
    {
        menu.PlacementTarget = anchor;
        menu.MaxWidth = ActualWidth;
        menu.MaxHeight = ActualHeight;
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
        menu.IsOpen = true;
    }

    private void CloseCaptureMenus()
    {
        if (MoreMenu.IsOpen) MoreMenu.IsOpen = false;
        if (LoupeMenu.IsOpen) LoupeMenu.IsOpen = false;
    }
}
