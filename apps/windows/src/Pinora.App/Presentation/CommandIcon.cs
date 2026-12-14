using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pinora.App.Presentation;

internal static class CommandIcon
{
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static TextBlock Symbol(string glyph) => new()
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

    internal static void Apply(Button button, string glyph, string label)
    {
        button.Content = Symbol(glyph);
        button.Width = button.Height = 34;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(1);
        button.BorderThickness = new Thickness(0);
        Describe(button, label);
    }

    internal static MenuItem Menu(string glyph, string label)
    {
        FrameworkElement icon = glyph.StartsWith('M') ? new System.Windows.Shapes.Path
        {
            Width = 20, Height = 20, Data = Geometry.Parse(glyph), Stroke = SystemColors.MenuTextBrush,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeThickness = 1.5
        } : Symbol(glyph);
        if (icon is System.Windows.Shapes.Path path)
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Ink");
        var item = new MenuItem { Header = icon };
        Describe(item, label);
        item.SetResourceReference(FrameworkElement.StyleProperty, "PinCommand");
        return item;
    }
}
