using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed class ScrollProgress : Window, IDisposable
{
    private readonly Image picture = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock status = new() { HorizontalAlignment = HorizontalAlignment.Center };

    private ScrollProgress(Action pause)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = ShowInTaskbar = false;
        Topmost = true;
        Width = 160;
        Height = 286;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");
        var button = new Button();
        CommandIcon.Apply(button, "\uE769", Ui.Chinese ? "暂停滚动截图" : "Pause scrolling capture");
        button.Click += (_, _) => pause();
        DockPanel.SetDock(button, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(4), Children = { button, status, picture } };
    }

    internal static PixelRect? Position(PixelRect area, PixelRect work, int w, int h)
    {
        if (work.Width < w || work.Height < h)
            return null;
        int x = Math.Clamp(area.X, work.X, work.Right - w);
        int y = Math.Clamp(area.Y, work.Y, work.Bottom - h);
        PixelRect[] candidates = [new(work.Right - w, y, w, h), new(work.X, y, w, h),
            new(x, work.Y, w, h), new(x, work.Bottom - h, w, h)];
        foreach (var box in candidates)
            if (box.Intersect(area).IsEmpty)
                return box;
        return null;
    }

    public static ScrollProgress? Open(PixelRect area, Action pause)
    {
        var view = new ScrollProgress(pause) { Opacity = 0 };
        try
        {
            var work = NativeDesktop.EnumerateMonitors().First(m => m.Bounds.Intersect(area) == area).WorkArea;
            view.Show();
            var handle = new WindowInteropHelper(view).Handle;
            NativeDesktop.PlaceWindow(handle, new(work.X, work.Y, 160, 286));
            var dpi = VisualTreeHelper.GetDpi(view);
            if (Position(area, work, (int)Math.Ceiling(160 * dpi.DpiScaleX),
                (int)Math.Ceiling(286 * dpi.DpiScaleY)) is { } box)
            {
                NativeDesktop.PlaceWindow(handle, box);
                if (PinDesktop.Bounds(handle) is { } actual && actual.Intersect(area).IsEmpty)
                {
                    view.Opacity = 1;
                    return view;
                }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        view.Close();
        return null;
    }

    public void Update(BitmapSource source, int frames, int height)
    {
        picture.Source = source;
        status.Text = Ui.Chinese ? $"{frames} 帧 · {height} px" : $"{frames} frames · {height} px";
    }

    public void Dispose() => Close();
}
