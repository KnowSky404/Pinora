using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed partial class OverlayWindow
{
    private readonly Button loupeButton = new();
    internal ContextMenu LoupeMenu { get; } = new();
    private bool loupeEnabled;
    private readonly TextBlock loupeActive = CommandIcon.Symbol("\uE73E");
    private LoupePreferences loupeSettings;
    internal event Action<LoupePreferences>? LoupeChanged;

    private void AddLoupeControls()
    {
        ConfigureCommand(loupeButton, "\uE721", Ui.LoupeOff, "CaptureMagnifier", ToggleLoupeFromToolbar);
        var icon = (TextBlock)loupeButton.Content;
        loupeButton.Content = null;
        loupeActive.FontSize = 9;
        loupeActive.HorizontalAlignment = HorizontalAlignment.Right;
        loupeActive.VerticalAlignment = VerticalAlignment.Top;
        loupeButton.Content = new Grid { Width = 30, Height = 26, Children = { icon, loupeActive } };
        loupeButton.BorderThickness = new Thickness(0);
        buttons.Children.Add(loupeButton);
        SetLoupeState(false, loupeSettings);
        LoupeMenu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                var parent = LoupeMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsSubmenuOpen);
                switch (CaptureKeyboard.Escape(e.IsRepeat, menuOpen: true, submenuOpen: parent != null))
                {
                    case CaptureEscapeAction.CloseSubmenu when parent != null:
                        parent.IsSubmenuOpen = false;
                        parent.Focus();
                        break;
                    case CaptureEscapeAction.CloseMenu:
                        LoupeMenu.IsOpen = false;
                        loupeButton.Focus();
                        break;
                }
            }
            else if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (!e.IsRepeat) ToolRequested?.Invoke(Key.M);
            }
        };
    }

    private void ToggleLoupeFromToolbar()
    {
        bool settingsWasOpen = LoupeMenu.IsOpen;
        ToolRequested?.Invoke(Key.M);
        if (!loupeEnabled || settingsWasOpen) return;
        PopulateLoupeOptions(LoupeMenu);
        OpenCaptureMenu(LoupeMenu, loupeButton);
    }

    internal void SetLoupeState(bool active, LoupePreferences settings)
    {
        loupeSettings = settings;
        loupeEnabled = active && !settings.Disabled;
        if (!loupeEnabled && LoupeMenu.IsOpen) LoupeMenu.IsOpen = false;
        if (loupe.IsValueCreated) loupe.Value.Configure(settings);
        if (settings.Disabled) return;
        string label = active ? Ui.LoupeOn : Ui.LoupeOff;
        loupeActive.Visibility = active ? Visibility.Visible : Visibility.Hidden;
        loupeButton.SetResourceReference(Control.BackgroundProperty, active ? "Selected" : "Surface");
        AutomationProperties.SetItemStatus(loupeButton, label);
        CommandIcon.DescribeAction(loupeButton, $"{label} (M)", $"{label}\n{Ui.MagnifyMCopyColorFChange}");
    }

    private void PopulateLoupeOptions(ItemsControl menu)
    {
        MenuItem Choice(string id, string label, bool selected, Func<LoupePreferences, LoupePreferences> change)
        {
            var choice = LoupeMenuItem(id, label);
            choice.IsCheckable = true;
            choice.IsChecked = selected;
            choice.Click += (_, _) => LoupeChanged?.Invoke(change(loupeSettings));
            return choice;
        }

        menu.Items.Clear();
        var scales = LoupeMenuItem("Zoom", $"{Ui.LoupeSize} · {loupeSettings.Scale}×");
        foreach (int scale in new[] { 4, 7, 9, 12, 13, 18, loupeSettings.Scale }.Distinct().Order())
            scales.Items.Add(Choice($"Zoom{scale}", $"{scale}×", loupeSettings.Scale == scale, value => value with { Scale = scale }));
        var grid = LoupeMenuItem("Grid", Ui.LoupeGrid);
        foreach (int size in new[] { 5, 9, 15 })
            grid.Items.Add(Choice($"Grid{size}", $"{size} × {size}", loupeSettings.GridSize == size, value => value with { GridSize = size }));
        grid.Items.Add(new Separator());
        grid.Items.Add(Choice("Guides", Ui.LoupeGuides, loupeSettings.GridLines, value => value with { GridLines = !value.GridLines }));
        var marker = LoupeMenuItem("Marker", Ui.LoupeMarker);
        foreach (var (key, label) in new[] { ("outline", Ui.LoupeOutline), ("crosshair", Ui.LoupeCrosshair), ("hidden", Ui.LoupeHidden) })
            marker.Items.Add(Choice($"Marker-{key}", label, loupeSettings.Marker == key, value => value with { Marker = key }));
        menu.Items.Add(scales);
        menu.Items.Add(grid);
        menu.Items.Add(marker);
    }

    private static MenuItem LoupeMenuItem(string id, string label)
    {
        var item = new MenuItem { Header = label };
        AutomationProperties.SetAutomationId(item, "CaptureMagnifier" + id);
        AutomationProperties.SetName(item, label);
        return item;
    }
}
