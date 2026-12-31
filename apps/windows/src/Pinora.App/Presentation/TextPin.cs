using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal static class TextPin
{
    private const int CardWidth = 160, CardHeight = 100;

    public static ImportedImage Create(string source, long budget)
    {
        var text = PinContent.DisplayText(source);
        var color = PinContent.Color(text);
        FormattedText? layout = null;
        int width = CardWidth, height = CardHeight;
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

    // Reopening retains the flattened source but not its editable layer. Check the
    // entire card, including marks outside a thumbnail, before replacing its pixels.
    internal static bool IsSolidCard(BitmapSource source, PixelColor color)
    {
        if (source.PixelWidth != CardWidth || source.PixelHeight != CardHeight ||
            (source.Format != PixelFormats.Pbgra32 && source.Format != PixelFormats.Bgra32))
            return false;

        var pixels = new byte[CardWidth * CardHeight * 4];
        source.CopyPixels(pixels, CardWidth * 4, 0);
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i] != color.B || pixels[i + 1] != color.G || pixels[i + 2] != color.R || pixels[i + 3] != 255)
                return false;
        return true;
    }

    public static void EditCard(PinWindow owner, PixelColor current, bool protect, Action<ImportedImage> apply)
    {
        var input = new TextBox { Text = current.Format(SampleFormat.Hex), Padding = new Thickness(5), MaxLength = 60 };
        AutomationProperties.SetName(input, Ui.Chinese ? "色卡颜色" : "Card color");
        var output = new TextBlock { Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
        string warning = Ui.Chinese
            ? "确认替换为纯色色卡。这会永久删除当前图像上的所有标注，无法撤销。"
            : "Replace with a solid color and permanently delete all annotations on this image. This cannot be undone.";
        var confirm = new CheckBox
        {
            Content = new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(0, 0, 0, 12)
        };
        AutomationProperties.SetName(confirm, warning);
        var save = new Button { Content = Ui.Apply };
        var cancel = new Button { Content = Ui.Cancel, IsCancel = true, Margin = new Thickness(0, 6, 0, 0) };
        var dialog = new Window
        {
            Title = Ui.PinoraEditColor, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 320, MinWidth = 240, SizeToContent = SizeToContent.Height,
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new StackPanel { Margin = new Thickness(16), Children = { input, output, confirm, save, cancel } }
            }
        };
        dialog.SetResourceReference(FrameworkElement.StyleProperty, "Dialog");
        DialogLayout.Track(dialog, followContentSize: true);
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };

        bool NeedsConfirmation(PixelColor rgb) => protect && rgb != current;
        bool CanApply(PixelColor rgb) => !NeedsConfirmation(rgb) || confirm.IsChecked == true;
        void Preview()
        {
            var value = PinContent.Color(input.Text);
            bool replacing = value is { } next && NeedsConfirmation(next);
            confirm.Visibility = replacing ? Visibility.Visible : Visibility.Collapsed;
            save.IsDefault = !replacing;
            save.IsEnabled = value is { } valid && CanApply(valid);
            output.Text = Ui.EnterRGBRRGGBBOrRgbR;
            if (value is not { } rgb) return;
            output.Text = "";
            foreach (var format in Enum.GetValues<SampleFormat>())
                output.Text += rgb.Format(format) + "\n";
        }
        input.TextChanged += (_, _) =>
        {
            confirm.IsChecked = false;
            Preview();
        };
        confirm.Checked += (_, _) => Preview();
        confirm.Unchecked += (_, _) => Preview();
        Preview();
        save.Click += (_, _) =>
        {
            if (PinContent.Color(input.Text) is not { } rgb || !CanApply(rgb)) return;
            if (rgb != current)
                apply(Create(rgb.Format(SampleFormat.Hex), CardWidth * CardHeight));
            dialog.Close();
        };
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat && e.Key == Key.Enter) e.Handled = true;
        };
        dialog.ShowDialog();
    }
}
