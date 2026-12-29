using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class RegionFields : StackPanel
{
    private readonly TextBox[] fields = new TextBox[4];
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    public event Action? Dismissed;
    public event Func<PixelRect, bool>? Submitted;

    private readonly SelectionMemory memory;
    private readonly PixelRect display;
    private readonly ComboBox presets = new() { Width = 134, IsEditable = true };
    private bool dip;

    internal bool PresetOwns(Key key) =>
        presets.IsDropDownOpen || presets.IsKeyboardFocusWithin && key != Key.Escape;

    public RegionFields(SelectionMemory memory, PixelRect display)
    {
        this.memory = memory;
        this.display = display;
        Visibility = Visibility.Collapsed;
        string[] names = ["X", "Y", Ui.Width, Ui.Height];
        var inputs = new WrapPanel();
        for (int i = 0; i < names.Length; i++)
        {
            var field = new TextBox { Width = 70, MaxLength = 11, Padding = new Thickness(3) };
            AutomationProperties.SetName(field, names[i]);
            fields[i] = field;
            var pair = new StackPanel { Orientation = Orientation.Horizontal };
            pair.Children.Add(new Label { Content = names[i], Target = field });
            pair.Children.Add(field);
            inputs.Children.Add(pair);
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
                    status.Text = Ui.EnterALargerPixelBoxFor;
            };
            buttons.Children.Add(aspect);
        }
        var apply = new Button { Content = Ui.Apply, Margin = new Thickness(2), Padding = new Thickness(8, 3, 8, 3) };
        apply.Click += (_, _) => Apply();
        buttons.Children.Add(apply);
        var cancel = new Button { Content = Ui.Cancel, Margin = new Thickness(2), Padding = new Thickness(8, 3, 8, 3) };
        cancel.Click += (_, _) => Dismissed?.Invoke();
        buttons.Children.Add(cancel);
        Children.Add(buttons);
        var options = new WrapPanel();
        options.Children.Add(presets);
        AutomationProperties.SetName(presets, Ui.PresetName);
        void Button(string caption, Action action)
        {
            var button = new Button { Content = caption, Margin = new Thickness(2), Padding = new Thickness(5, 3, 5, 3) };
            button.Click += (_, _) => action();
            options.Children.Add(button);
        }
        Button(Ui.Store, () =>
        {
            if (Read() is not { } value || !memory.Store(presets.Text, value))
                status.Text = Ui.CheckBoundsOrNameCharactersPresets;
            else
            {
                RefreshNames();
                status.Text = Ui.SavedForThisDisplayLayoutUntil;
            }
        });
        Button(Ui.Load, () =>
        {
            if (memory.Presets.TryGetValue(presets.Text.Trim(), out var value))
                Populate(value);
            else
                status.Text = Ui.ChooseAPreset;
        });
        Button(Ui.Remove, () =>
        {
            memory.Presets.Remove(presets.Text.Trim());
            presets.Text = "";
            RefreshNames();
        });
        Button("px ⇄ DIP", () =>
        {
            if (Read() is { } value)
            {
                dip = !dip;
                Populate(value);
            }
        });
        Children.Add(options);
        SetResourceReference(TextElement.ForegroundProperty, "Ink");
        Children.Add(status);
    }

    private void RefreshNames()
    {
        string name = presets.Text;
        presets.ItemsSource = new System.Collections.Generic.List<string>(memory.Presets.Keys);
        presets.Text = name;
    }

    public void Populate(PixelRect box)
    {
        RefreshNames();
        var dpi = VisualTreeHelper.GetDpi(this);
        fields[0].Text = dip ? ((box.X - (double)display.X) / dpi.DpiScaleX).ToString("0.###") : box.X.ToString();
        fields[1].Text = dip ? ((box.Y - (double)display.Y) / dpi.DpiScaleY).ToString("0.###") : box.Y.ToString();
        fields[2].Text = dip ? (box.Width / dpi.DpiScaleX).ToString("0.###") : box.Width.ToString();
        fields[3].Text = dip ? (box.Height / dpi.DpiScaleY).ToString("0.###") : box.Height.ToString();
        status.Text = dip ? Ui.DIPRelativeToThisDisplayEsc : Ui.DesktopPixelsEscToDismiss;
    }

    public void FocusFirst()
    {
        fields[0].Focus();
        fields[0].SelectAll();
    }

    private PixelRect? Read()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int[] values = new int[4];
        for (int i = 0; i < values.Length; i++)
        {
            if (!double.TryParse(fields[i].Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture, out double n) || !double.IsFinite(n))
                return null;
            if (dip)
                n = Math.Round(n * (i % 2 == 0 ? dpi.DpiScaleX : dpi.DpiScaleY), MidpointRounding.AwayFromZero)
                    + (i == 0 ? display.X : i == 1 ? display.Y : 0);
            if (n < int.MinValue || n > int.MaxValue || n != Math.Truncate(n))
                return null;
            values[i] = (int)n;
        }
        return new PixelRect(values[0], values[1], values[2], values[3]);
    }

    public void Apply()
    {
        if (Read() is not { } value || Submitted?.Invoke(value) != true)
            status.Text = Ui.CheckDesktopBoundsDisplayOverlapAnd;
    }
}
