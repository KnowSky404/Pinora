using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal static class DialogLayout
{
    // Both rectangles come from Win32 in physical desktop pixels, including negative origins.
    internal static PixelRect Fit(PixelRect bounds, PixelRect work)
    {
        int width = Math.Min(bounds.Width, work.Width), height = Math.Min(bounds.Height, work.Height);
        return new(Math.Clamp(bounds.X, work.X, work.Right - width),
            Math.Clamp(bounds.Y, work.Y, work.Bottom - height), width, height);
    }

    internal static Action Track(Window window, FrameworkElement? header = null, bool followContentSize = false)
    {
        if (header != null)
        {
            // Keep space for the preview and bottom commands when controls wrap.
            window.SizeChanged += (_, _) => header.MaxHeight = window.SizeToContent == SizeToContent.Manual
                ? Math.Max(80, window.ActualHeight * .46) : double.PositiveInfinity;
        }

        double? minWidth = null, minHeight = null;
        void EnsureVisible()
        {
            if (!window.IsVisible || window.WindowState != WindowState.Normal) return;
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == 0 || PinDesktop.Bounds(handle) is not { IsEmpty: false } bounds) return;
            try
            {
                var work = NativeDesktop.EnumerateMonitors().MaxBy(m => m.Bounds.Intersect(bounds).Area).WorkArea;
                if (work.IsEmpty) return;
                var dpi = VisualTreeHelper.GetDpi(window);
                window.MinWidth = Math.Min(minWidth ??= window.MinWidth, Math.Floor(work.Width / dpi.DpiScaleX));
                window.MinHeight = Math.Min(minHeight ??= window.MinHeight, Math.Floor(work.Height / dpi.DpiScaleY));
                var fitted = Fit(bounds, work);
                if (fitted != bounds) NativeDesktop.PlaceWindow(handle, fitted);
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                // A display may have disappeared. Leave positioning to Windows.
            }
        }

        window.Loaded += (_, _) => EnsureVisible();
        if (followContentSize)
        {
            // A warning can appear below a dialog that was already fitted on load.
            window.SizeChanged += (_, _) =>
            {
                if (window.IsLoaded && window.SizeToContent != SizeToContent.Manual)
                    window.Dispatcher.InvokeAsync(EnsureVisible, DispatcherPriority.Loaded);
            };
        }
        window.DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, window))
                window.Dispatcher.InvokeAsync(EnsureVisible, DispatcherPriority.Loaded);
        };
        return EnsureVisible;
    }
}
