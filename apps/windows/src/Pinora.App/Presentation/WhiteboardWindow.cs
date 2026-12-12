using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal readonly record struct Whiteboard(int Width, int Height, bool Transparent)
{
    public bool IsValid => Width is >= 1 and <= 8192 && Height is >= 1 and <= 8192 &&
        (long)Width * Height <= CapturedFrame.MaxPixels;

    public BitmapSource Create()
    {
        if (!IsValid)
            throw new ArgumentOutOfRangeException(nameof(Width));
        byte[] pixels = new byte[Width * Height * 4];
        if (!Transparent)
            Array.Fill(pixels, byte.MaxValue);
        var image = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, pixels, Width * 4);
        image.Freeze();
        return image;
    }
}

internal sealed class WhiteboardWindow : Window
{
    public Whiteboard? Choice { get; private set; }

    public WhiteboardWindow()
    {
        Title = "Pinora · New whiteboard";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        var width = new TextBox { Text = "800", MaxLength = 4, Padding = new Thickness(5) };
        var height = new TextBox { Text = "600", MaxLength = 4, Padding = new Thickness(5) };
        var transparent = new CheckBox { Content = "Transparent background", Margin = new Thickness(0, 12, 0, 8) };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 5, 12, 5) };
        var create = new Button { Content = "Create and edit", IsDefault = true, Padding = new Thickness(12, 5, 12, 5) };
        create.Click += (_, _) =>
        {
            if (int.TryParse(width.Text, out int w) && int.TryParse(height.Text, out int h) &&
                new Whiteboard(w, h, transparent.IsChecked == true) is { IsValid: true } value)
            {
                Choice = value;
                DialogResult = true;
            }
            else
                error.Text = "Enter 1–8192 pixels per side and at most 48 million pixels.";
        };
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new Label { Content = "_Width (px)", Target = width }, width,
                new Label { Content = "_Height (px)", Target = height }, height,
                transparent, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 12, 0, 0), Children = { cancel, create } }
            }
        };
    }
}
