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
        SetResourceReference(StyleProperty, "Dialog");
        DialogLayout.Track(this);
        Title = Ui.PinoraNewWhiteboard;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        var width = new TextBox { Text = "800", MaxLength = 4, Padding = new Thickness(5) };
        var height = new TextBox { Text = "600", MaxLength = 4, Padding = new Thickness(5) };
        var transparent = new CheckBox { Content = Ui.TransparentBackground, Margin = new Thickness(0, 12, 0, 8) };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var cancel = new Button { Content = Ui.Cancel, IsCancel = true, Padding = new Thickness(12, 5, 12, 5) };
        var create = new Button { Content = Ui.CreateAndEdit, IsDefault = true, Padding = new Thickness(12, 5, 12, 5) };
        create.Click += (_, _) =>
        {
            if (int.TryParse(width.Text, out int w) && int.TryParse(height.Text, out int h) &&
                new Whiteboard(w, h, transparent.IsChecked == true) is { IsValid: true } value)
            {
                Choice = value;
                DialogResult = true;
            }
            else
                error.Text = Ui.EnterPixelsPerSideAndAt;
        };
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new Label { Content = Ui.WidthPx, Target = width }, width,
                new Label { Content = Ui.HeightPx, Target = height }, height,
                transparent, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 12, 0, 0), Children = { cancel, create } }
            }
        };
    }
}
