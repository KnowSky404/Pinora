using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class RegionFields : StackPanel
{
    private readonly TextBox[] fields = new TextBox[4];
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    public event Action? Dismissed;
    public event Func<PixelRect, bool>? Submitted;

    public RegionFields()
    {
        Visibility = Visibility.Collapsed;
        string[] names = ["X", "Y", "Width", "Height"];
        var inputs = new WrapPanel();
        for (int i = 0; i < names.Length; i++)
        {
            var field = new TextBox { Width = 70, MaxLength = 11, Padding = new Thickness(3) };
            AutomationProperties.SetName(field, names[i] + " in physical pixels");
            fields[i] = field;
            inputs.Children.Add(new Label { Content = names[i], Target = field });
            inputs.Children.Add(field);
        }
        Children.Add(inputs);
        var buttons = new WrapPanel();
        foreach (var (w, h) in new[] { (1, 1), (4, 3), (3, 2), (16, 9), (9, 16) })
        {
            var aspect = new Button { Content = $"{w}:{h}", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(2) };
            aspect.Click += (_, _) =>
            {
                if (Read() is { } rect && SelectionTools.FitAspect(rect, w, h) is { } fit)
                    Populate(fit);
                else
                    status.Text = "Enter a larger pixel box for this ratio.";
            };
            buttons.Children.Add(aspect);
        }
        var apply = new Button { Content = "Apply", Margin = new Thickness(2), Padding = new Thickness(8, 3, 8, 3) };
        apply.Click += (_, _) => Apply();
        buttons.Children.Add(apply);
        var cancel = new Button { Content = "Cancel", Margin = new Thickness(2), Padding = new Thickness(8, 3, 8, 3) };
        cancel.Click += (_, _) => Dismissed?.Invoke();
        buttons.Children.Add(cancel);
        Children.Add(buttons);
        Children.Add(status);
    }

    public void Populate(PixelRect box)
    {
        int i = 0;
        foreach (int n in new[] { box.X, box.Y, box.Width, box.Height })
            fields[i++].Text = n.ToString();
        status.Text = "Physical pixels · Fit ratio inside box · Esc to dismiss";
    }

    public void FocusFirst()
    {
        fields[0].Focus();
        fields[0].SelectAll();
    }

    private PixelRect? Read() =>
        int.TryParse(fields[0].Text, out int x) && int.TryParse(fields[1].Text, out int y) &&
        int.TryParse(fields[2].Text, out int w) && int.TryParse(fields[3].Text, out int h)
            ? new PixelRect(x, y, w, h) : null;

    public void Apply()
    {
        if (Read() is not { } value || Submitted?.Invoke(value) != true)
            status.Text = "Check desktop bounds, display overlap and 48 MP limit.";
    }
}
