using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pinora.App.Presentation;

internal static class CommandIcon
{
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    internal static TextBlock Symbol(string glyph) => new()
    {
        Text = glyph, FontFamily = glyph[0] < 0xE000 ? new FontFamily("Segoe UI Symbol") : Symbols, FontSize = 16,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    internal static void Describe(FrameworkElement control, string label)
    {
        control.ToolTip = label;
        AutomationProperties.SetName(control, label);
        ToolTipService.SetInitialShowDelay(control, 250);
        ToolTipService.SetShowOnDisabled(control, true);
    }

    internal static void DescribeAction(FrameworkElement control, string label, string? help = null)
    {
        Describe(control, label);
        EnableActionHelp(control, help ?? label);
    }

    private static void EnableActionHelp(FrameworkElement control, string help)
    {
        control.ToolTip = help;
        AutomationProperties.SetHelpText(control, help);
        ToolTipService.SetShowsToolTipOnKeyboardFocus(control, true);
    }

    internal static void ApplyAction(Button button, string glyph, string label)
    {
        Apply(button, glyph, label);
        EnableActionHelp(button, label);
    }

    internal static Button StartGroup(Button button)
    {
        button.Margin = new Thickness(9, 1, 1, 1);
        return button;
    }

    internal static void MakePrimary(Button button)
    {
        StartGroup(button);
        button.BorderThickness = new Thickness(1);
        button.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
    }

    internal static void Apply(Button button, string glyph, string label)
    {
        button.Content = Symbol(glyph);
        button.Width = button.Height = 34;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(1);
        button.BorderThickness = new Thickness(0);
        Describe(button, label);
    }
}
