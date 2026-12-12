using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal static class TextPin
{
    public static ImportedImage Create(string source, long budget)
    {
        var text = PinContent.DisplayText(source);
        var color = PinContent.Color(text);
        FormattedText? layout = null;
        int width = 160, height = 100;
        Brush brush = Brushes.White;
        if (color is { } rgb)
            brush = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        else
        {
            layout = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 16, Brushes.Black, 1) { MaxTextWidth = 640, Trimming = TextTrimming.None };
            if (layout.Height > 1536)
                throw new InvalidDataException();
            width = (int)Math.Ceiling(layout.WidthIncludingTrailingWhitespace) + 24;
            height = (int)Math.Ceiling(layout.Height) + 24;
        }
        if ((long)width * height > budget)
            throw new InvalidDataException();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        DrawingVisual visual = new();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
            if (layout != null)
                dc.DrawText(layout, new Point(12, 12));
        }
        bitmap.Render(visual);
        bitmap.Freeze();
        return new(bitmap, Text: source, Color: color);
    }

    public static void EditCard(PinWindow owner, PixelColor current, Action<ImportedImage> apply)
    {
        var input = new TextBox { Text = current.Format(SampleFormat.Hex), Padding = new Thickness(5) };
        var output = new TextBlock { Margin = new Thickness(0, 8, 0, 8) };
        var save = new Button { Content = "Apply", IsDefault = true };
        var dialog = new Window
        {
            Title = "Pinora · Edit color", Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 320, SizeToContent = SizeToContent.Height,
            Content = new StackPanel { Margin = new Thickness(16), Children = { input, output, save } }
        };
        void Preview()
        {
            save.IsEnabled = PinContent.Color(input.Text) != null;
            output.Text = "Enter #RGB, #RRGGBB or rgb(r,g,b)";
            if (PinContent.Color(input.Text) is not { } rgb)
                return;
            output.Text = "";
            foreach (var format in Enum.GetValues<SampleFormat>())
                output.Text += rgb.Format(format) + "\n";
        }
        input.MaxLength = 60;
        input.TextChanged += (_, _) => Preview();
        Preview();
        save.Click += (_, _) =>
        {
            if (PinContent.Color(input.Text) is { } rgb)
            {
                apply(Create(rgb.Format(SampleFormat.Hex), 16000));
                dialog.Close();
            }
        };
        dialog.ShowDialog();
    }
}
