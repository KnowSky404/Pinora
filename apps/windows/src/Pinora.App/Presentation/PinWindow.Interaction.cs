using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Windows.Shell;
using System.Windows.Threading;
using Pinora.Platform.Windows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindow
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal int Number { get; }
    internal bool PositionLocked { get; private set; }
    private readonly MenuItem position = new() { Header = Ui.LockPosition };
    private readonly TextBlock feedback = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(7, 3, 7, 3),
        Background = SystemColors.InfoBrush, Foreground = SystemColors.InfoTextBrush,
        TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private readonly DispatcherTimer hideFeedback = new();

    private void Hint(string text, int milliseconds = 1400)
    {
        hideFeedback.Interval = TimeSpan.FromMilliseconds(milliseconds);
        feedback.Text = text;
        feedback.Visibility = Visibility.Visible;
        hideFeedback.Stop();
        hideFeedback.Start();
    }

    internal void ToggleLock(bool notify = true)
    {
        PositionLocked = !PositionLocked;
        var chrome = WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = 0;
        chrome.ResizeBorderThickness = new Thickness(PositionLocked ? 0 : 5);
        ResizeMode = PositionLocked ? ResizeMode.NoResize : ResizeMode.CanResize;
        image.Cursor = PositionLocked ? Cursors.Arrow : Cursors.SizeAll;
        position.Header = PositionLocked ? Ui.UnlockPosition : Ui.LockPosition;
        CommandIcon.Describe(position, PositionLocked ? Ui.UnlockPosition : Ui.LockPosition);
        UpdateTitle();
        if (notify) Hint(PositionLocked ? Ui.Locked : Ui.Unlocked);
    }

    private void SetOpacity(int percent)
    {
        percent = Math.Clamp(percent, 20, 100);
        Opacity = percent / 100d;
        Hint((Ui.Chinese ? "不透明度 " : "Opacity ") + percent + "%");
        UpdateTitle();
    }

    private void AlignFrame()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        frame.StrokeThickness = borderWidth / dpi.DpiScaleX;
        selectionRing.BorderThickness = new Thickness(1 / dpi.DpiScaleX);
        if (viewport.Content != image || image.ActualWidth <= 0 || image.ActualHeight <= 0) return;
        var source = (BitmapSource)image.Source;
        double scale = Math.Min(image.ActualWidth / source.PixelWidth, image.ActualHeight / source.PixelHeight);
        double width = source.PixelWidth * scale, height = source.PixelHeight * scale;
        var origin = image.TranslatePoint(new Point((image.ActualWidth - width) / 2,
            (image.ActualHeight - height) / 2), viewport);
        var visible = Rect.Intersect(new Rect(origin, new Size(width, height)),
            new Rect(0, 0, viewport.ViewportWidth, viewport.ViewportHeight));
        if (visible.IsEmpty) return;
        frame.Width = selectionRing.Width = visible.Width;
        frame.Height = selectionRing.Height = visible.Height;
        frame.RenderTransform = selectionRing.RenderTransform = new TranslateTransform(visible.X, visible.Y);
    }

    private void ResizeAroundPointer(double scale, Point pointer)
    {
        if (PositionLocked || WindowState != WindowState.Normal || PinDesktop.Bounds(Handle) is not { } bounds) return;
        var work = NativeDesktop.EnumerateMonitors().MaxBy(m => m.Bounds.Intersect(bounds).Area).WorkArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var source = (BitmapSource)image.Source;
        int width = Math.Min(work.Width, Math.Max((int)Math.Ceiling(MinWidth * dpi.DpiScaleX), (int)Math.Round(source.PixelWidth * scale)));
        int height = Math.Min(work.Height, Math.Max((int)Math.Ceiling(MinHeight * dpi.DpiScaleY), (int)Math.Round(source.PixelHeight * scale)));
        int x = bounds.X + (int)Math.Round(pointer.X * dpi.DpiScaleX * (1 - (double)width / bounds.Width));
        int y = bounds.Y + (int)Math.Round(pointer.Y * dpi.DpiScaleY * (1 - (double)height / bounds.Height));
        NativeDesktop.PlaceWindow(Handle, DialogLayout.Fit(new(x, y, width, height), work));
    }

    internal bool ImageDoubleClick(ModifierKeys modifiers)
    {
        if (editing != null) return false;
        if (modifiers == ModifierKeys.None) Close();
        else if (modifiers == ModifierKeys.Shift && CanToggleWholeThumbnail) ToggleWholeThumbnail();
        else return false;
        return true;
    }

    internal void Wheel(int delta, ModifierKeys modifiers, Point pointer)
    {
        if (delta == 0 || (modifiers & (ModifierKeys.Windows | ModifierKeys.Alt)) != 0)
            return;
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            SetOpacity((int)Math.Round(Opacity * 100) + Math.Sign(delta) * 5);
            return;
        }
        if (playback != null && modifiers == ModifierKeys.None)
        {
            if (!busy)
            {
                playback.ChangeRate(Math.Sign(delta));
                Hint($"{playback.Rate:0.##}×");
                UpdateTitle();
            }
            return;
        }

        // Fit can start outside the manual zoom range. Step back toward it without reversing.
        double current = CurrentScale();
        if (delta > 0 ? current >= 16 : current <= .01) return;
        double scale = delta > 0 ? Math.Min(16, current * 1.2) : Math.Max(.01, current / 1.2);

        // Preserve the image coordinate under the pointer when scrollbars appear.
        var before = pointer;
        var relative = viewport.TranslatePoint(before, image);
        double w = image.ActualWidth, h = image.ActualHeight;
        if (IsVisible && w > 0 && h > 0)
        {
            var screen = viewport.PointToScreen(pointer);
            try { ResizeAroundPointer(scale, pointer); }
            catch (System.ComponentModel.Win32Exception) { /* Keep zoom inside the current window. */ }
            before = viewport.PointFromScreen(screen);
        }
        SetZoom(scale);
        if (w > 0 && h > 0 && IsVisible)
        {
            viewport.UpdateLayout();
            var after = image.TranslatePoint(new Point(Math.Clamp(relative.X / w, 0, 1) * image.ActualWidth,
                Math.Clamp(relative.Y / h, 0, 1) * image.ActualHeight), viewport);
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + after.X - before.X);
            viewport.ScrollToVerticalOffset(viewport.VerticalOffset + after.Y - before.Y);
        }
        Hint(ZoomLabel(scale));
    }

    internal string RecoveryLabel(PixelRect[] screens)
    {
        string label = Ui.Chinese ? $"取回贴图 {Number}" : $"Recover pin {Number}";
        if (PinDesktop.Through(Handle)) label += Ui.Chinese ? " · 鼠标穿透" : " · Click-through";
        if (!IsVisible) label += Ui.Chinese ? " · 已隐藏" : " · Hidden";
        if (WindowState == WindowState.Minimized) label += Ui.Chinese ? " · 已最小化" : " · Minimized";
        else if (screens.Length > 0 && PinDesktop.Bounds(Handle) is { IsEmpty: false } bounds &&
                 !PinWindows.Reachable(bounds, screens))
            label += Ui.Chinese ? " · 屏幕外" : " · Off-screen";
        if (PositionLocked) label += " · " + Ui.Locked;
        var group = manager.Groups.FirstOrDefault(folder => folder.Id == Group)?.Name
            ?? (Ui.Chinese ? $"分组 {Group}" : $"Group {Group}");
        var source = DisplayedPixels;
        return $"{label} · {group} · {source.PixelWidth}×{source.PixelHeight} · {Opacity:P0}";
    }
}
