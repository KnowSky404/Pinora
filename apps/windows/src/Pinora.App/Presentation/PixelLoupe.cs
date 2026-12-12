using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class PixelLoupe : Border
{
    private readonly TextBlock value = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock hint = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly WriteableBitmap tile = new(9, 9, 96, 96, PixelFormats.Bgra32, null);
    private readonly byte[] pixels = new byte[9 * 9 * 4];
    private string? color;

    public PixelLoupe()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Background = SystemColors.WindowBrush;
        BorderBrush = SystemColors.ActiveBorderBrush;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(6);
        var image = new Image { Width = 108, Height = 108, Source = tile };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var grid = new Grid { Width = 108, Height = 108, Children = { image } };
        for (int i = 1; i < 9; i++)
        {
            grid.Children.Add(new Border { Background = Brushes.Gray, Opacity = .5, Width = 1,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(i * 12, 0, 0, 0) });
            grid.Children.Add(new Border { Background = Brushes.Gray, Opacity = .5, Height = 1,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, i * 12, 0, 0) });
        }
        grid.Children.Add(new Border { Width = 14, Height = 14, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1),
            Child = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1) } });
        Child = new StackPanel { Children = { grid, value, hint } };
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
        for (int y = 0; y < 9; y++)
        for (int x = 0; x < 9; x++)
        {
            if (PixelColor.Read(frame, new(point.X + x - 4, point.Y + y - 4)) is not { } pixel)
                continue;
            int offset = (9 * y + x) * 4;
            pixels[offset] = pixel.B;
            pixels[offset + 1] = pixel.G;
            pixels[offset + 2] = pixel.R;
            pixels[offset + 3] = 255;
        }
        tile.WritePixels(new Int32Rect(0, 0, 9, 9), pixels, 36, 0);
        value.Text = $"{point.X}, {point.Y}   {color}";
        hint.Text = "F2 Copy · F3 Format · M Hide";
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
        try
        {
            Clipboard.SetText(color);
            hint.Text = "Copied";
        }
        catch (ExternalException)
        {
            hint.Text = "Clipboard busy · F2 to retry";
        }
    }
}
