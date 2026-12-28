using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.Core;

namespace Pinora.App.Presentation;

public sealed class HexColorField : UserControl
{
    private readonly TextBox input = new() { Width = 82, Padding = new Thickness(5) };
    private readonly Border swatch = new() { Width = 18, Height = 18, BorderThickness = new Thickness(1) };
    private readonly Button open = new() { Padding = new Thickness(5) };
    private readonly Popup popup;
    private readonly Button apply = new() { Content = Ui.Apply };
    private readonly StackPanel options = new();
    private readonly StackPanel layout = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel presets = new() { MaxWidth = 190 };
    private readonly Slider[] channels = [Channel(), Channel(), Channel()];
    private bool allowEmpty, synchronizing;
    private string original = "";

    public HexColorField()
    {
        Focusable = true;
        IsTabStop = false;
        input.Tag = this;
        input.TextChanged += (_, _) => UpdatePreview();
        swatch.SetResourceReference(Border.BorderBrushProperty, "Outline");
        open.Content = swatch;
        CommandIcon.Describe(open, Ui.PickColor);
        layout.Children.Add(input);
        layout.Children.Add(open);
        options.Children.Add(presets);
        string[] labels = [Ui.Red, Ui.Green, Ui.Blue];
        for (int i = 0; i < channels.Length; i++)
        {
            var slider = channels[i];
            options.Children.Add(new Label { Content = labels[i], Target = slider });
            AutomationProperties.SetName(slider, labels[i]);
            slider.ValueChanged += (_, _) =>
            {
                if (!synchronizing)
                    Text = Format(Color.FromRgb((byte)channels[0].Value, (byte)channels[1].Value, (byte)channels[2].Value));
            };
            options.Children.Add(slider);
        }
        var cancel = new Button { Content = Ui.Cancel };
        options.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { cancel, apply } });
        var frame = new Border { Tag = this, Child = options, Padding = new Thickness(8), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Outline");
        popup = new Popup { PlacementTarget = open, Placement = PlacementMode.Bottom, StaysOpen = false, Child = frame };
        layout.Children.Add(popup);
        Content = layout;
        UpdatePreview();
        open.Click += (_, _) =>
        {
            original = Text;
            SyncChannels(PreviewColor ?? Colors.White);
            popup.IsOpen = true;
            channels[0].Focus();
        };
        apply.Click += (_, _) =>
        {
            Text = Format(Color.FromRgb((byte)channels[0].Value, (byte)channels[1].Value, (byte)channels[2].Value));
            ClosePicker();
        };
        cancel.Click += (_, _) => CancelPicker();
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            CancelPicker();
            e.Handled = true;
        };
        GotKeyboardFocus += (_, e) =>
        {
            if (ReferenceEquals(e.NewFocus, this)) input.Focus();
        };
    }

    private void SyncChannels(Color color)
    {
        synchronizing = true;
        try
        {
            channels[0].Value = color.R;
            channels[1].Value = color.G;
            channels[2].Value = color.B;
        }
        finally { synchronizing = false; }
    }

    // Keep precise hex editing in the picker when the field shares a row with selection controls.
    internal void UseSwatchButton()
    {
        layout.Children.Remove(input);
        layout.Children.Insert(0, new TextBlock { Text = Label, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 3, 0) });
        options.Children.Insert(0, input);
        input.Margin = new Thickness(0, 0, 0, 6);
        input.Width = double.NaN;
        swatch.CornerRadius = new CornerRadius(9);
        open.Width = 36;
        open.Height = 32;
        open.Margin = new Thickness(2);
        open.Padding = new Thickness(0);
        open.SetResourceReference(BorderBrushProperty, "ToolbarRule");
        open.SetResourceReference(BackgroundProperty, "ToolbarSurface");
        popup.Closed += (_, _) => { if (!IsValid) Text = original; };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (IsValid && !e.IsRepeat) ClosePicker();
        };
        void UpdateSwatch()
        {
            apply.IsEnabled = IsValid;
            if (popup.IsOpen && IsValid && PreviewColor is { } color) SyncChannels(color);
            CommandIcon.DescribeAction(open, Ui.PickColor, IsValid ? $"{Ui.PickColor} · {Text}" : Ui.InvalidHexColor);
        }
        TextChanged += (_, _) => UpdateSwatch();
        UpdateSwatch();
    }

    internal void SetPalette(System.Collections.Generic.IEnumerable<(string Label, Color Color)> colors)
    {
        foreach (var (label, color) in colors)
        {
            var sample = new Border { Width = 16, Height = 16, Background = FrozenBrush(color), BorderThickness = new Thickness(1) };
            sample.SetResourceReference(Border.BorderBrushProperty, "Outline");
            var button = new Button { Content = sample, Padding = new Thickness(3) };
            CommandIcon.Describe(button, label);
            button.Click += (_, _) =>
            {
                Text = Format(color);
                ClosePicker();
            };
            presets.Children.Add(button);
        }
    }

    private static Slider Channel() => new()
    {
        Minimum = 0, Maximum = 255, TickFrequency = 1, IsSnapToTickEnabled = true,
        SmallChange = 1, LargeChange = 16, Width = 176, AutoToolTipPlacement = AutoToolTipPlacement.TopLeft
    };

    public string Text { get => input.Text; set => input.Text = value; }
    public string Label { get => AutomationProperties.GetName(input); set => AutomationProperties.SetName(input, value); }
    public bool AllowEmpty
    {
        get => allowEmpty;
        set { allowEmpty = value; UpdatePreview(); }
    }
    internal bool IsValid => (AllowEmpty && Text.Length == 0) || ExportPreset.IsHex(Text);
    internal Color? PreviewColor { get; private set; }
    internal event EventHandler? TextChanged;
    internal static bool Owns(TextBox field) => field.Tag is HexColorField;
    internal static bool HandlePickerInput(KeyEventArgs e)
    {
        for (var visual = e.OriginalSource as Visual; visual != null; visual = VisualTreeHelper.GetParent(visual) as Visual)
        {
            var field = visual as HexColorField ?? (visual as Border)?.Tag as HexColorField;
            if (field?.popup.IsOpen != true) continue;
            // The host can see tunneling input before the popup's own handler.
            if (e.Key == Key.Escape)
            {
                field.CancelPicker();
                e.Handled = true;
            }
            return true;
        }
        return false;
    }

    internal static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal static string Format(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    internal void FocusInput()
    {
        input.Focus();
        input.SelectAll();
    }

    private void UpdatePreview()
    {
        if (IsValid)
        {
            PreviewColor = Text.Length == 0 ? null : (Color)ColorConverter.ConvertFromString(Text);
            swatch.Background = PreviewColor is { } color ? FrozenBrush(color) : Brushes.Transparent;
            input.ClearValue(Control.BorderBrushProperty);
            input.ToolTip = AllowEmpty ? Ui.BlankForTransparentOrRRGGBB : "#RRGGBB";
            AutomationProperties.SetHelpText(input, (string)input.ToolTip);
        }
        else
        {
            input.SetResourceReference(Control.BorderBrushProperty, "Warning");
            input.ToolTip = Ui.InvalidHexColor;
            AutomationProperties.SetHelpText(input, Ui.InvalidHexColor);
        }
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClosePicker()
    {
        popup.IsOpen = false;
        open.Focus();
    }

    private void CancelPicker()
    {
        Text = original;
        ClosePicker();
    }
}
