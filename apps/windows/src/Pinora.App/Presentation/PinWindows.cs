using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed class PinWindows
{
    private const int MaxPins = 12;
    private const long MaxPinPixels = 24_000_000;
    private readonly List<(Window Window, long Pixels)> open = [];

    public Window[] HideForCapture()
    {
        Window[] visible = open.Select(pin => pin.Window).Where(pin => pin.IsVisible).ToArray();
        foreach (Window window in visible)
            window.Hide();

        return visible;
    }

    public void RestoreAfterCapture(IEnumerable<Window> windows)
    {
        foreach (Window window in windows)
            if (open.Any(pin => pin.Window == window))
                window.Show();
    }

    public void Add(BitmapSource bitmap, PixelPoint endpoint)
    {
        long pixels = (long)bitmap.PixelWidth * bitmap.PixelHeight;
        if (open.Count >= MaxPins || open.Sum(pin => pin.Pixels) + pixels > MaxPinPixels)
            throw new InvalidOperationException("Pin limit reached. Close an existing pin or select a smaller region.");

        var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, Cursor = Cursors.SizeAll };
        var window = new Window
        {
            Title = "Pinora pin",
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Content = image,
            Background = SystemColors.WindowBrush,
            Width = 280,
            Height = 180,
            Opacity = 0
        };
        image.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                window.DragMove();
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                window.Close();
        };
        MenuItem close = new() { Header = "Close pin" };
        close.Click += (_, _) => window.Close();
        image.ContextMenu = new ContextMenu { Items = { close } };
        window.Closed += (_, _) => open.RemoveAll(pin => pin.Window == window);

        MonitorInfo[] monitors = NativeDesktop.EnumerateMonitors();
        PixelRect work = (monitors.FirstOrDefault(monitor => monitor.Bounds.Contains(endpoint)) is { Handle: not 0 } match
            ? match : monitors[0]).WorkArea;
        double scale = Math.Min(1, Math.Min(work.Width * 0.7 / bitmap.PixelWidth, work.Height * 0.7 / bitmap.PixelHeight));
        int width = Math.Min(work.Width, Math.Max(180, (int)(bitmap.PixelWidth * scale) + 16));
        int height = Math.Min(work.Height, Math.Max(96, (int)(bitmap.PixelHeight * scale) + 48));
        try
        {
            window.Show();
            NativeDesktop.PlaceWindow(new WindowInteropHelper(window).Handle, new PixelRect(
                Math.Clamp(endpoint.X, work.X, work.Right - width),
                Math.Clamp(endpoint.Y, work.Y, work.Bottom - height), width, height));
            open.Add((window, pixels));
            window.Opacity = 1;
        }
        catch
        {
            window.Close();
            throw;
        }
    }

    public void CloseAll()
    {
        foreach (Window window in open.Select(pin => pin.Window).ToArray())
            window.Close();
    }
}
