using System;
using System.Windows;
using System.Windows.Data;
using Pinora.Core;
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

    internal static Grid MenuSymbol(string glyph)
    {
        var icon = Symbol(glyph);
        icon.Margin = new Thickness(0, 0, 7, 0);
        return WithChevron(icon);
    }

    internal static Grid ActiveToolSymbol(string id) => WithChevron(
        new Viewbox { Width = 18, Height = 18, Child = DrawingSymbol(id), HorizontalAlignment = HorizontalAlignment.Left });

    private static Grid WithChevron(FrameworkElement icon)
    {
        var arrow = Symbol("\uE70D");
        arrow.FontSize = 8;
        arrow.HorizontalAlignment = HorizontalAlignment.Right;
        return new Grid { Width = 27, Children = { icon, arrow } };
    }

    internal static System.Windows.Shapes.Path DrawingSymbol(string id) =>
        DrawingSymbol(Enum.Parse<MarkTool>(ToolbarRegistry.DrawingName(id)));

    internal static System.Windows.Shapes.Path DrawingSymbol(MarkTool tool)
    {
        var path = new System.Windows.Shapes.Path
        {
            Width = 20, Height = 20, StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = ToolIcons.For(tool)
        };
        path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding("Foreground")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1)
        });
        return path;
    }

    internal static MenuItem ActionItem(System.Windows.Controls.Primitives.ButtonBase button, string id,
        string prefix, string? header = null)
    {
        header ??= ToolbarLabels.Command(id);
        var item = new MenuItem
        {
            Icon = ToolbarRegistry.Get(id).IsDrawing ? DrawingSymbol(id) : Symbol(((TextBlock)button.Content).Text),
            Header = header, MinHeight = 32, IsEnabled = button.IsEnabled,
            InputGestureText = AutomationProperties.GetAcceleratorKey(button),
            IsChecked = button is RadioButton { IsChecked: true }
        };
        // Keep the accessible name aligned with the visible command. Help retains aliases and limitations.
        DescribeAction(item, prefix + header, prefix + AutomationProperties.GetHelpText(button));
        AutomationProperties.SetAutomationId(item, AutomationProperties.GetAutomationId(button) + "MenuItem");
        AutomationProperties.SetAcceleratorKey(item, item.InputGestureText);
        return item;
    }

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

    internal static void ApplyAction(Button button, string glyph, string label, string? help = null)
    {
        Apply(button, glyph, label);
        EnableActionHelp(button, help ?? label);
    }

    internal static Button StartGroup(Button button)
    {
        button.Margin = new Thickness(9, 1, 1, 1);
        return button;
    }

    internal static void MakePrimary(Button button)
    {
        StartGroup(button);
        button.BorderThickness = new Thickness(0);
        button.SetResourceReference(FrameworkElement.StyleProperty, "ToolbarPrimary");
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
