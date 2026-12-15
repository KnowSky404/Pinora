using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class PinRegion : Window
{
    public PixelRect? Crop { get; private set; }
    public bool Thumbnail { get; private set; }
    public double? Scale { get; private set; }

    public PinRegion(BitmapSource source)
    {
        SetResourceReference(StyleProperty, "Dialog");
        DialogLayout.Track(this);
        Title = Ui.PinoraSelectPixelsOrScale;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Topmost = true;
        Width = 620;
        Height = 480;
        MinWidth = 460;
        MinHeight = 350;
        int w = source.PixelWidth, h = source.PixelHeight;
        var view = new Image { Source = source, Stretch = Stretch.Fill, Width = w, Height = h, Cursor = Cursors.Cross };
        var canvas = new Canvas { Width = w, Height = h, Children = { view } };
        var border = new Border { IsHitTestVisible = false, BorderBrush = new SolidColorBrush(Color.FromRgb(40, 100, 71)),
            Background = new SolidColorBrush(Color.FromArgb(48, 40, 100, 71)) };
        canvas.Children.Add(border);
        var panel = new DockPanel { Margin = new Thickness(12) };
        var bar = new WrapPanel();
        var inputs = new WrapPanel();
        TextBox Field(Panel parent, string label, int value)
        {
            var field = new TextBox { Width = 58, Text = value.ToString(), Padding = new Thickness(3) };
            parent.Children.Add(new Label { Content = label, Target = field });
            parent.Children.Add(field);
            return field;
        }
        var x = Field(inputs, "X", 0);
        var y = Field(inputs, "Y", 0);
        var width = Field(inputs, Ui.Width, w);
        var height = Field(inputs, Ui.Height, h);
        var status = new TextBlock { Text = Ui.DragToSelectCropsOpenA, Margin = new Thickness(4) };
        var pixels = Field(bar, Ui.Pixels, w);
        void Button(Panel parent, string label, Action click)
        {
            var button = new Button { Content = label, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(2) };
            button.Click += (_, _) => click();
            parent.Children.Add(button);
        }
        void Zoom(int basis)
        {
            if (!int.TryParse(pixels.Text, out int value) || value / (double)basis is < .01 or > 16)
            {
                status.Text = Ui.EnterADimensionWithin;
                return;
            }
            Scale = value / (double)basis;
            DialogResult = true;
        }
        PixelRect? Read() => int.TryParse(x.Text, out int left) && int.TryParse(y.Text, out int top) &&
            int.TryParse(width.Text, out int a) && int.TryParse(height.Text, out int b) &&
            left >= 0 && top >= 0 && a > 0 && b > 0 && a <= w - left && b <= h - top
            ? new(left, top, a, b) : null;
        void Apply(bool thumbnail)
        {
            if (Read() is not { } region)
            {
                status.Text = Ui.CheckPixelBounds;
                return;
            }
            Thumbnail = thumbnail;
            Crop = region;
            DialogResult = true;
        }
        void Preview()
        {
            if (Read() is not { } area)
            {
                border.Visibility = Visibility.Collapsed;
                return;
            }
            border.Visibility = Visibility.Visible;
            Canvas.SetLeft(border, area.X);
            Canvas.SetTop(border, area.Y);
            border.Width = area.Width;
            border.Height = area.Height;
            border.BorderThickness = new Thickness(Math.Max(1, Math.Max(w, h) / 400.0));
        }
        foreach (var field in new[] { x, y, width, height })
            field.TextChanged += (_, _) => Preview();
        PixelPoint Point(MouseEventArgs e)
        {
            var p = e.GetPosition(view);
            return new(Math.Clamp((int)p.X, 0, w - 1), Math.Clamp((int)p.Y, 0, h - 1));
        }
        PixelPoint start = default;
        void Select(MouseEventArgs e)
        {
            var box = PixelRect.FromPointerDrag(start, Point(e));
            x.Text = box.X.ToString();
            y.Text = box.Y.ToString();
            width.Text = box.Width.ToString();
            height.Text = box.Height.ToString();
        }
        view.MouseLeftButtonDown += (_, e) => { start = Point(e); view.CaptureMouse(); Select(e); };
        view.MouseMove += (_, e) => { if (view.IsMouseCaptured) Select(e); };
        view.MouseLeftButtonUp += (_, e) => { if (view.IsMouseCaptured) { Select(e); view.ReleaseMouseCapture(); } };
        Button(bar, Ui.SetWidth, () => Zoom(w));
        Button(bar, Ui.SetHeight, () => Zoom(h));
        Button(bar, Ui.CropToNewPin, () => Apply(false));
        Button(bar, Ui.Thumbnail, () => Apply(true));
        bar.Children.Add(new Button { Content = Ui.Cancel, IsCancel = true });
        foreach (var element in new FrameworkElement[] { bar, inputs, status })
        {
            DockPanel.SetDock(element, Dock.Bottom);
            panel.Children.Add(element);
        }
        panel.Children.Add(new Viewbox { Child = canvas });
        Content = panel;
        Preview();
    }

    internal static BitmapSource Extract(BitmapSource image, PixelRect area)
    {
        var pixels = new byte[CapturedFrame.ByteCount(area)];
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        converted.CopyPixels(new Int32Rect(area.X, area.Y, area.Width, area.Height), pixels, area.Width * 4, 0);
        var bitmap = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgra32, null, pixels, area.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
