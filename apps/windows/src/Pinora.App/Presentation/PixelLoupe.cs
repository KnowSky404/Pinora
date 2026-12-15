using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class PixelLoupe : Border
{
    private readonly TextBlock value = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock hint = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly LoupePreferences settings;
    private int side, scale, marker;
    internal int Side => side;
    private WriteableBitmap tile = null!;
    private readonly ScaleTransform fit = new();
    private readonly Grid grid = new();
    private readonly byte[] pixels = new byte[15 * 15 * 4];
    private string? color;

    public PixelLoupe(LoupePreferences? preferences = null)
    {
        settings = preferences ?? new();
        side = settings.GridSize;
        scale = settings.Scale;
        marker = settings.Marker switch { "crosshair" => 1, "hidden" => 2, _ => 0 };
        SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Ink");
        grid.LayoutTransform = fit;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(BorderBrushProperty, "Outline");
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(6);
        Child = new StackPanel { Children = { grid, value, hint } };
        Rebuild();
    }

    public void StyleKey(Key key)
    {
        if (key == Key.F9)
            side = side == 5 ? 9 : side == 9 ? 15 : 5;
        if (key == Key.F10)
            marker = (marker + 1) % 3;
        if (key == Key.F11)
            scale = scale == 7 ? 9 : scale == 9 ? 13 : 7;
        if (key is Key.Add or Key.Subtract)
            scale = Math.Clamp(scale + (key == Key.Add ? 1 : -1), 4, 18);
        Rebuild();
    }

    private void Rebuild()
    {
        grid.Children.Clear();
        grid.Width = grid.Height = side * scale;
        tile = new(side, side, 96, 96, PixelFormats.Bgra32, null);
        var image = new Image { Source = tile };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        grid.Children.Add(image);
        for (int i = 1; settings.GridLines && i < side; i++)
        {
            grid.Children.Add(new Border { Background = Brushes.Gray, Opacity = .5, Width = 1,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(i * scale, 0, 0, 0) });
            grid.Children.Add(new Border { Background = Brushes.Gray, Opacity = .5, Height = 1,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, i * scale, 0, 0) });
        }
        if (marker == 0)
            grid.Children.Add(new Border { Width = scale + 2, Height = scale + 2, BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(1),
                Child = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1) } });
        if (marker == 1)
        {
            grid.Children.Add(new Border { Width = 1, Background = Brushes.DeepSkyBlue });
            grid.Children.Add(new Border { Height = 1, Background = Brushes.DeepSkyBlue });
        }
    }

    public void Sample(CapturedFrame frame, PixelPoint point, SampleFormat format, DpiScale dpi, Size size)
    {
        var sample = PixelColor.Read(frame, point);
        color = sample?.Format(format);
        if (sample == null)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Array.Clear(pixels);
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            if (PixelColor.Read(frame, new(point.X + x - side / 2, point.Y + y - side / 2)) is not { } pixel)
                continue;
            int offset = (side * y + x) * 4;
            pixels[offset] = pixel.B;
            pixels[offset + 1] = pixel.G;
            pixels[offset + 2] = pixel.R;
            pixels[offset + 3] = 255;
        }
        tile.WritePixels(new Int32Rect(0, 0, side, side), pixels, side * 4, 0);
        value.Text = settings.Coordinates ? $"{point.X}, {point.Y}   {color}" : color;
        hint.Visibility = settings.Tips == "show" || settings.Tips == "auto" && scale > 7
            ? Visibility.Visible : Visibility.Collapsed;
        // Keep the sample center and text visible on small displays and in short pins.
        double available = Math.Min(size.Width - 14, size.Height - (hint.Visibility == Visibility.Visible ? 60 : 40));
        double factor = Math.Clamp(available / grid.Width, .1, 1);
        if (fit.ScaleX != factor) fit.ScaleX = fit.ScaleY = factor;
        hint.Text = Ui.FCopyFFormatFStyle;
        Visibility = Visibility.Visible;
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        static double Place(double p, double length, double limit) =>
            p + length + 18 <= limit ? p + 18 : Math.Max(0, p - length - 18);
        Canvas.SetLeft(this, Place((point.X - frame.Bounds.X) / dpi.DpiScaleX, DesiredSize.Width, size.Width));
        Canvas.SetTop(this, Place((point.Y - frame.Bounds.Y) / dpi.DpiScaleY, DesiredSize.Height, size.Height));
    }

    public void Copy()
    {
        if (Visibility != Visibility.Visible || color == null)
            return;
        hint.Visibility = Visibility.Visible;
        try
        {
            Clipboard.SetText(color);
            hint.Text = Ui.CopiedLabel;
        }
        catch (ExternalException)
        {
            hint.Text = Ui.ClipboardBusyFToRetry;
        }
    }
}
