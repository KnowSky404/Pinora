using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed partial class OverlayWindow
{
    private readonly Button loupeButton = new();
    internal ContextMenu LoupeMenu { get; } = new();
    private readonly TextBlock loupeLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
    private LoupePreferences loupeSettings;
    internal event Action<LoupePreferences>? LoupeChanged;

    private void AddLoupeControls()
    {
        var options = new Button();
        CommandIcon.Apply(loupeButton, "\uE721", Ui.LoupeOff);
        var icon = (TextBlock)loupeButton.Content;
        loupeButton.Content = null;
        loupeButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, loupeLabel } };
        loupeButton.Width = double.NaN;
        loupeButton.Padding = new Thickness(6, 0, 6, 0);
        loupeButton.Click += (_, _) => ToolRequested?.Invoke(Key.M);
        CommandIcon.Apply(options, "\uE70D", Ui.LoupeOptions);
        options.Width = 25;
        options.Click += (_, _) =>
        {
            PopulateLoupeOptions();
            LoupeMenu.PlacementTarget = options;
            LoupeMenu.Placement = PlacementMode.Bottom;
            LoupeMenu.IsOpen = true;
        };
        buttons.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Children = { loupeButton, options }
        });
        SetLoupeState(false, loupeSettings);
    }

    internal void SetLoupeState(bool active, LoupePreferences settings)
    {
        loupeSettings = settings;
        if (loupe.IsValueCreated) loupe.Value.Configure(settings);
        if (settings.Disabled) return;
        string label = active ? Ui.LoupeOn : Ui.LoupeOff;
        loupeLabel.Text = label;
        loupeButton.SetResourceReference(Control.BackgroundProperty, active ? "Selected" : "Surface");
        AutomationProperties.SetName(loupeButton, $"{label} (M)");
        loupeButton.ToolTip = Ui.MagnifyMCopyColorFChange;
    }

    private void PopulateLoupeOptions()
    {
        MenuItem Choice(string label, bool selected, Func<LoupePreferences, LoupePreferences> change)
        {
            var choice = new MenuItem { Header = label, IsCheckable = true, IsChecked = selected };
            choice.Click += (_, _) => LoupeChanged?.Invoke(change(loupeSettings));
            return choice;
        }

        LoupeMenu.Items.Clear();
        var scales = new MenuItem { Header = $"{Ui.LoupeSize} · {loupeSettings.Scale}×" };
        foreach (int scale in new[] { 4, 7, 9, 12, 13, 18, loupeSettings.Scale }.Distinct().Order())
            scales.Items.Add(Choice($"{scale}×", loupeSettings.Scale == scale, value => value with { Scale = scale }));
        var grid = new MenuItem { Header = Ui.LoupeGrid };
        foreach (int size in new[] { 5, 9, 15 })
            grid.Items.Add(Choice($"{size} × {size}", loupeSettings.GridSize == size, value => value with { GridSize = size }));
        grid.Items.Add(new Separator());
        grid.Items.Add(Choice(Ui.LoupeGuides, loupeSettings.GridLines, value => value with { GridLines = !value.GridLines }));
        var marker = new MenuItem { Header = Ui.LoupeMarker };
        foreach (var (key, label) in new[] { ("outline", Ui.LoupeOutline), ("crosshair", Ui.LoupeCrosshair), ("hidden", Ui.LoupeHidden) })
            marker.Items.Add(Choice(label, loupeSettings.Marker == key, value => value with { Marker = key }));
        LoupeMenu.Items.Add(scales);
        LoupeMenu.Items.Add(grid);
        LoupeMenu.Items.Add(marker);
    }
}
