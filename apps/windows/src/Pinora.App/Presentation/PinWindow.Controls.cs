using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindow
{
    public Func<ImportedImage> Snapshot { get; }
    private bool snap, probing;
    private (BitmapSource Image, PixelRect Size, double Zoom, bool Maximized)? full;
    private bool WholeThumbnail => full is { } prior && ReferenceEquals(prior.Image, DisplayedPixels);
    private bool CanToggleWholeThumbnail => !busy && editing == null && !probing && playback == null &&
        !lifetime.IsCancellationRequested && (full == null || WholeThumbnail);
    private event Action<bool>? ThumbnailChanged;
    private readonly PixelLoupe probe;
    private SampleFormat format;
    private nint Handle => new WindowInteropHelper(this).Handle;

    private void SetupControls(PinWindows manager)
    {
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(Handle)?.AddHook(Move);
        };
        nint Move(nint hwnd, int message, nint wp, nint lp, ref bool handled)
        {
            // Block system-menu move/resize as well as caption and image dragging.
            if (PositionLocked && message == 0x0112 && ((int)wp & 0xFFF0) is 0xF000 or 0xF010 or 0xF030)
            {
                handled = true;
                return 0;
            }
            if (!PositionLocked && snap && message == 0x0216 && lp != 0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                try
                {
                    PinDesktop.Magnet(lp, manager.Neighbors(this), (int)Math.Ceiling(8 * VisualTreeHelper.GetDpi(this).DpiScaleX));
                    handled = true;
                    return 1;
                }
                catch (Exception) { snap = false; }
            }
            return 0;
        }
        image.MouseMove += (_, _) => { if (probing) Probe(); };
        image.MouseLeave += (_, _) => probe.Visibility = Visibility.Collapsed;
    }

    internal void EnableThrough()
    {
        try
        {
            if (probing) ToggleLoupe();
            PinDesktop.PassClicks(Handle, true);
            Hint(Ui.PinoraRestoreClicksFromTray, 3800);
        }
        catch (Win32Exception) { Hint(Ui.PinoraClickThroughUnavailable); }
    }

    public void RestoreClicks()
    {
        if (PinDesktop.Through(Handle))
            PinDesktop.PassClicks(Handle, false);
        UpdateTitle();
    }

    private void Region(PinWindows manager)
    {
        if (busy || lifetime.IsCancellationRequested)
            return;
        var source = DisplayedPixels;
        var dialog = new PinRegion(source) { Owner = this };
        if (dialog.ShowDialog() != true || lifetime.IsCancellationRequested)
            return;
        if (dialog.Scale is { } scale)
            SetZoom(scale);
        if (dialog.Crop is not { } crop)
            return;
        if (dialog.Thumbnail && playback != null)
        {
            Hint(Ui.PinoraCropAFrameToA);
            return;
        }
        if (dialog.Thumbnail && crop == new PixelRect(0, 0, source.PixelWidth, source.PixelHeight))
        {
            ShowThumbnail(source);
            return;
        }
        Run(async token =>
        {
            var result = await System.Threading.Tasks.Task.Run(() => PinRegion.Extract(source, crop), token);
            token.ThrowIfCancellationRequested();
            if (!dialog.Thumbnail)
                manager.Add(result, NativeDesktop.CursorPosition());
            else
                ShowThumbnail(result);
        });
    }

    internal void ToggleWholeThumbnail()
    {
        if (!CanToggleWholeThumbnail) return;
        if (full == null) ShowThumbnail(DisplayedPixels);
        else RestoreFull();
    }

    internal void ShowThumbnail(BitmapSource crop)
    {
        full ??= (DisplayedPixels, NormalSize(), zoom, WindowState == WindowState.Maximized);
        image.Source = crop;
        if (!PositionLocked)
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            var size = ThumbnailBounds(crop.PixelWidth, crop.PixelHeight, thumbnailSize, borderWidth);
            if (WholeThumbnail)
            {
                size.Width = Math.Min(size.Width, Width);
                size.Height = Math.Min(size.Height, Height);
            }
            Width = Math.Max(MinWidth, size.Width);
            Height = Math.Max(MinHeight, size.Height);
        }
        SetZoom(0);
        ThumbnailChanged?.Invoke(true);
    }

    private PixelRect NormalSize()
    {
        // RestoreBounds describes the normal window even when a locked pin must stay maximized.
        var bounds = RestoreBounds;
        if (bounds.IsEmpty) return default;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new(0, 0, (int)Math.Round(bounds.Width * dpi.DpiScaleX), (int)Math.Round(bounds.Height * dpi.DpiScaleY));
    }

    internal static Size ThumbnailBounds(int width, int height, int longestSide, int border)
    {
        double scale = (double)longestSide / Math.Max(width, height);
        return new Size(Math.Max(1, width * scale) + 2 * border, Math.Max(1, height * scale) + 2 * border);
    }

    private void RestoreFull()
    {
        if (busy || full is not { } prior)
            return;
        image.Source = prior.Image;
        full = null;
        if (!PositionLocked && WindowState != WindowState.Minimized)
        {
            // Maximizing a WPF window activates it. Never take focus from another window.
            bool maximize = IsActive && (prior.Maximized || WindowState == WindowState.Maximized);
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            try
            {
                if (!prior.Size.IsEmpty && PinDesktop.Bounds(Handle) is { IsEmpty: false } current)
                {
                    var target = PinWindows.FullPinBounds(current, prior.Size, NativeDesktop.EnumerateMonitors());
                    if (target != current) NativeDesktop.PlaceWindow(Handle, target);
                }
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                Hint(Ui.Chinese ? "已恢复完整贴图，无法还原窗口大小。" : "Full pin restored. Could not restore the window size.");
            }
            if (maximize && IsActive) WindowState = WindowState.Maximized;
        }
        SetZoom(prior.Zoom);
        ThumbnailChanged?.Invoke(false);
    }

    private void ToggleLoupe()
    {
        probing = !probing;
        if (probing)
            Probe();
        else
            probe.Visibility = Visibility.Collapsed;
    }

    private void Probe(Action<string>? copy = null)
    {
        if (!image.IsVisible || WindowState == WindowState.Minimized || image.Source is not BitmapSource source)
            return;
        Point p;
        try
        {
            // A stationary pointer may have no current WPF mouse input source.
            var cursor = NativeDesktop.CursorPosition();
            p = image.PointFromScreen(new Point(cursor.X, cursor.Y));
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            probe.Visibility = Visibility.Collapsed;
            return;
        }
        double scale = Math.Min(image.ActualWidth / source.PixelWidth, image.ActualHeight / source.PixelHeight);
        if (!(scale > 0))
            return;
        int x = (int)Math.Floor((p.X - (image.ActualWidth - source.PixelWidth * scale) / 2) / scale);
        int y = (int)Math.Floor((p.Y - (image.ActualHeight - source.PixelHeight * scale) / 2) / scale);
        if (x < 0 || x >= source.PixelWidth || y < 0 || y >= source.PixelHeight ||
            copy != null && viewport.InputHitTest(image.TranslatePoint(p, viewport)) != image)
        {
            probe.Visibility = Visibility.Collapsed;
            return;
        }
        int side = probe.Side;
        var box = new PixelRect(x - side / 2, y - side / 2, side, side).Intersect(new(0, 0, source.PixelWidth, source.PixelHeight));
        var data = new byte[box.Width * box.Height * 4];
        BitmapSource readable = source.Format == PixelFormats.Pbgra32
            ? new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0) : source;
        readable.CopyPixels(new Int32Rect(box.X, box.Y, box.Width, box.Height), data, box.Width * 4, 0);
        probe.Sample(new CapturedFrame(box, data), new(x, y), format, new DpiScale(1, 1), RenderSize);
        Canvas.SetLeft(probe, 0);
        Canvas.SetTop(probe, 0);
        if (copy != null) probe.Copy(copy);
    }
}
