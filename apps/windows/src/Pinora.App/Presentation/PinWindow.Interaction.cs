using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindow
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal int Number { get; }
    internal bool PositionLocked { get; private set; }
    private readonly MenuItem position = CommandIcon.Menu("\uE72E", Ui.LockPosition);
    private readonly TextBlock feedback = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(7, 3, 7, 3),
        Background = SystemColors.InfoBrush, Foreground = SystemColors.InfoTextBrush,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private readonly DispatcherTimer hideFeedback = new() { Interval = TimeSpan.FromMilliseconds(700) };

    private void Hint(string text)
    {
        feedback.Text = text;
        feedback.Visibility = Visibility.Visible;
        hideFeedback.Stop();
        hideFeedback.Start();
    }

    internal void ToggleLock(bool notify = true)
    {
        PositionLocked = !PositionLocked;
        var chrome = WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = PositionLocked ? 0 : 24;
        chrome.ResizeBorderThickness = new Thickness(PositionLocked ? 0 : 5);
        ResizeMode = PositionLocked ? ResizeMode.NoResize : ResizeMode.CanResize;
        image.Cursor = PositionLocked ? Cursors.Arrow : Cursors.SizeAll;
        ((TextBlock)position.Header).Text = PositionLocked ? "\uE785" : "\uE72E";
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

        // Preserve the image coordinate under the pointer when scrollbars appear.
        var before = pointer;
        var relative = viewport.TranslatePoint(before, image);
        double w = image.ActualWidth, h = image.ActualHeight;
        double scale = Math.Clamp(CurrentScale() * (delta > 0 ? 1.2 : 1 / 1.2), .01, 16);
        SetZoom(scale);
        if (w > 0 && h > 0 && IsVisible)
        {
            viewport.UpdateLayout();
            var after = image.TranslatePoint(new Point(Math.Clamp(relative.X / w, 0, 1) * image.ActualWidth,
                Math.Clamp(relative.Y / h, 0, 1) * image.ActualHeight), viewport);
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + after.X - before.X);
            viewport.ScrollToVerticalOffset(viewport.VerticalOffset + after.Y - before.Y);
        }
        Hint($"{scale:P0}");
    }

    internal string RecoveryLabel()
    {
        var source = (BitmapSource)image.Source;
        string label = Ui.Chinese ? $"取回贴图 {Number} · 分组 {Group}" : $"Recover pin {Number} · Group {Group}";
        label += $" · {source.PixelWidth}×{source.PixelHeight} · {Opacity:P0}";
        if (!IsVisible) label += Ui.Chinese ? " · 已隐藏" : " · Hidden";
        if (PositionLocked) label += " · " + Ui.Locked;
        if (PinDesktop.Through(Handle)) label += Ui.Chinese ? " · 鼠标穿透" : " · Click-through";
        return label;
    }
}
