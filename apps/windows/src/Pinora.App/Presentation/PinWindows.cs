using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindows
{
    private CapturePreferences preferences = new();
    internal CapturePreferences Preferences
    {
        get => preferences;
        set
        {
            preferences = value;
            TrimClosed();
        }
    }
    private const int MaxPins = 12;
    private const long MaxPinPixels = 24_000_000;
    private readonly List<PinWindow> open = [];

    // Charge GIF frames and original bytes just like open pins. Keep a separate bounded session cache.
    private readonly List<(ImportedImage Source, long Pixels)> closed = [];
    private void TrimClosed()
    {
        while (closed.Count > preferences.RecoverableClosedPins || closed.Sum(entry => entry.Pixels) > MaxPinPixels)
            closed.RemoveAt(0);
    }
    private Window[] order = [];
    private bool remember;
    public bool Remember
    {
        get => remember;
        set
        {
            remember = value;
            if (!value)
                closed.Clear();
        }
    }

    public void Reopen()
    {
        if (closed.Count == 0)
            throw new InvalidOperationException(Ui.NoClosedPinRetained);
        var item = closed[^1].Source;
        Add(item.Image, NativeDesktop.CursorPosition(), item.Animation, item.Text, item.Color);
        closed.RemoveAt(closed.Count - 1);
    }

    internal int ClickThroughCount => open.Count(pin => PinDesktop.Through(new WindowInteropHelper(pin).Handle));

    internal (int Number, string Label, Guid Id)[] Entries()
    {
        if (open.Count == 0) return [];
        PixelRect[] screens;
        try { screens = NativeDesktop.EnumerateMonitors().Select(m => m.WorkArea).ToArray(); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // A display switch must not remove the recovery commands from the tray.
            screens = [];
        }
        return open.OrderBy(pin => pin.Number)
            .Select(pin => (pin.Number, pin.RecoveryLabel(screens), pin.Id)).ToArray();
    }

    internal void Recover(Guid id)
    {
        var pin = open.FirstOrDefault(item => item.Id == id);
        if (pin == null)
            return;
        pin.RestoreClicks();
        ShowPin(pin);
        if (pin.WindowState == WindowState.Minimized)
            pin.WindowState = WindowState.Normal;
        // A monitor may have disappeared while this pin was hidden. Keep reachable pins in place.
        var handle = new WindowInteropHelper(pin).Handle;
        if (PinDesktop.Bounds(handle) is { IsEmpty: false } bounds)
        {
            var monitors = NativeDesktop.EnumerateMonitors();
            var point = NativeDesktop.CursorPosition();
            var work = (monitors.FirstOrDefault(m => m.Bounds.Contains(point)) is { Handle: not 0 } match
                ? match : monitors[0]).WorkArea;
            var fitted = RecoveryBounds(bounds, monitors.Select(m => m.WorkArea), work);
            if (fitted != bounds)
                NativeDesktop.PlaceWindow(handle, fitted);
        }
        pin.Activate();
    }

    internal static PixelRect RecoveryBounds(PixelRect bounds, IEnumerable<PixelRect> screens, PixelRect fallback) =>
        Reachable(bounds, screens) ? bounds : DialogLayout.Fit(bounds, fallback);

    internal static PixelRect FullPinBounds(PixelRect thumbnail, PixelRect original, MonitorInfo[] monitors)
    {
        var bounds = original with { X = thumbnail.X, Y = thumbnail.Y };
        var work = monitors.MaxBy(m => m.Bounds.Intersect(thumbnail).Area).WorkArea;
        return RecoveryBounds(bounds, monitors.Select(m => m.WorkArea), work);
    }

    internal static bool Reachable(PixelRect bounds, IEnumerable<PixelRect> screens)
    {
        var caption = bounds with { Height = Math.Min(32, bounds.Height) };
        foreach (var screen in screens)
        {
            var intersection = screen.Intersect(caption);
            if (intersection.Width >= Math.Min(64, caption.Width) && intersection.Height >= Math.Min(16, caption.Height))
                return true;
        }
        return false;
    }

    public void RecoverClicks()
    {
        foreach (var pin in open.ToArray())
            pin.RestoreClicks();
    }

    public IEnumerable<PixelRect> Neighbors(PinWindow pin) => open.Where(p => p != pin && p.IsVisible)
        .Select(p => PinDesktop.Bounds(new WindowInteropHelper(p).Handle)).OfType<PixelRect>();

    private Window[] Ordered()
    {
        if (open.Count < 2) return [.. open];
        var stack = PinDesktop.Stack();
        return open.OrderByDescending(pin => stack.GetValueOrDefault(new WindowInteropHelper(pin).Handle, int.MaxValue))
            .Cast<Window>().ToArray();
    }

    public Action<string>? Dropped { get; set; }

    public long Available => open.Count >= MaxPins ? 0 : MaxPinPixels - open.Sum(pin => pin.Pixels);

    public void HideAll()
    {
        // A second hide, or a hide during group isolation, must not replace the original stack.
        var stack = Ordered();
        HideVisible(stack);
        if (order.Length == 0)
            order = stack.Where(IsOpen).ToArray();
    }

    private bool IsOpen(Window window) => open.Any(pin => pin == window);

    public Window[] HideForCapture() => HideVisible(Ordered());

    // A modal dialog disables pins without putting itself above topmost windows.
    internal Window[] HideForDialog() =>
        open.Count == 0 ? [] : HideVisible(Ordered().Where(pin => pin.Topmost));

    internal void RestoreAfterDialog(Window[] hidden)
    {
        if (hidden.Length == 0) return;
        // An editor can deliver a new pin before its modal window closes.
        var added = open.Where(pin => pin.IsVisible && pin.Topmost).ToArray();
        RestoreAfterCapture(hidden);
        foreach (var pin in added)
        {
            if (!pin.IsVisible || !pin.Topmost) continue;
            try { NativeDesktop.RaiseWithoutActivation(new WindowInteropHelper(pin).Handle); }
            catch (Win32Exception error) { CaptureMetrics.Log.OperationFailed(error.HResult); }
        }
    }

    private Window[] HideVisible(IEnumerable<Window> stack)
    {
        var visible = stack.Where(pin => pin.IsVisible).ToArray();
        try
        {
            foreach (Window window in visible)
            {
                if (window.ContextMenu is { } menu) menu.IsOpen = false;
                window.Hide();
            }
            return visible;
        }
        catch
        {
            // Capture has no snapshot to restore until this method returns.
            RestoreAfterCapture(visible);
            throw;
        }
    }

    private static void ShowPin(Window pin)
    {
        if (pin.IsVisible) return;
        // WPF rejects Show() with Maximized and ShowActivated=false. A hidden HWND
        // keeps its native state, so show it without activation before restoring the property.
        bool maximized = pin.WindowState == WindowState.Maximized && !pin.ShowActivated;
        if (maximized) pin.WindowState = WindowState.Normal;
        try { pin.Show(); }
        finally
        {
            if (maximized) pin.WindowState = WindowState.Maximized;
        }
    }

    public void RestoreAfterCapture(IEnumerable<Window> windows)
    {
        Exception? failure = null;
        foreach (Window window in windows)
        {
            if (!IsOpen(window)) continue;
            try { ShowPin(window); }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                failure ??= error;
            }
        }
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    internal bool CanAdd(RecentImage[] images) =>
        images.Length > 0 && images.Length <= MaxPins - open.Count && images.Sum(item => item.Pixels) <= Available;

    internal void AddBatch(RecentImage[] images, PixelPoint endpoint)
    {
        if (!CanAdd(images))
            throw new InvalidOperationException(Ui.PinLimitReachedCloseAnExisting);
        var added = new List<PinWindow>();
        var retained = closed.ToArray();
        try
        {
            var monitors = NativeDesktop.EnumerateMonitors();
            var work = (monitors.FirstOrDefault(m => m.Bounds.Contains(endpoint)) is { Handle: not 0 } match
                ? match : monitors[0]).WorkArea;
            int last = Math.Max(1, images.Length - 1);
            int dx = Math.Clamp((work.Width * 3 / 10 - 16) / last, 0, 26);
            int dy = Math.Clamp((work.Height * 3 / 10 - 48) / last, 0, 26);
            int x = Math.Clamp(endpoint.X, work.X, work.X + Math.Max(0, work.Width * 3 / 10 - 16 - dx * last));
            int y = Math.Clamp(endpoint.Y, work.Y, work.Y + Math.Max(0, work.Height * 3 / 10 - 48 - dy * last));
            for (int i = 0; i < images.Length; i++)
                added.Add(Add(images[i].Image, new(x + i * dx, y + i * dy)));
        }
        catch
        {
            foreach (var pin in added)
                pin.Close();
            closed.Clear();
            closed.AddRange(retained);
            throw;
        }
    }

    public PinWindow Add(BitmapSource bitmap, PixelPoint endpoint, Animation? animation = null,
        string? text = null, PixelColor? color = null, PixelRect? captureBounds = null)
    {
        long pixels = (long)bitmap.PixelWidth * bitmap.PixelHeight * (animation?.Frames.Length ?? 1)
            + ((animation?.Original.Length ?? 0) + 3) / 4;
        if (pixels > Available)
            throw new InvalidOperationException(Ui.PinLimitReachedCloseAnExisting);

        MonitorInfo[] monitors = NativeDesktop.EnumerateMonitors();
        PixelRect work = (monitors.FirstOrDefault(monitor => monitor.Bounds.Contains(endpoint)) is { Handle: not 0 } match
            ? match : monitors[0]).WorkArea;
        double scale = Math.Min(1, Math.Min(work.Width * 0.7 / bitmap.PixelWidth, work.Height * 0.7 / bitmap.PixelHeight));
        int width = Math.Min(work.Width, Math.Max(16, (int)Math.Round(bitmap.PixelWidth * scale)));
        int height = Math.Min(work.Height, Math.Max(16, (int)Math.Round(bitmap.PixelHeight * scale)));
        int number = Enumerable.Range(1, MaxPins).First(n => open.All(pin => pin.Number != n));
        var window = new PinWindow(bitmap, this, animation, pixels, text, color, number) { Opacity = 0 };
        window.Closed += (_, _) =>
        {
            if (open.Remove(window) && remember)
            {
                closed.Add((window.Snapshot(), window.Pixels));
                TrimClosed();
            }
            LeaveFocus(window);
            order = order.Where(item => item != window).ToArray();
        };

        try
        {
            window.MoveTo(CurrentGroup);
            window.Show();
            // Live captures already carry physical desktop coordinates, including negative origins.
            var target = new PixelRect(Math.Clamp(endpoint.X, work.X, work.Right - width),
                Math.Clamp(endpoint.Y, work.Y, work.Bottom - height), width, height);
            if (captureBounds is { IsEmpty: false } area && monitors.Any(m => !m.Bounds.Intersect(area).IsEmpty))
            {
                target = bitmap.PixelWidth == area.Width && bitmap.PixelHeight == area.Height
                    ? area : DialogLayout.Fit(new PixelRect(area.X, area.Y, width, height),
                        monitors.MaxBy(m => m.Bounds.Intersect(area).Area).WorkArea);
            }
            NativeDesktop.PlaceWindow(new WindowInteropHelper(window).Handle, target);
            open.Add(window);
            window.Opacity = Preferences.PinOpacity / 100d;
            return window;
        }
        catch
        {
            window.Close();
            throw;
        }
    }

    public void Isolate(int group)
    {
        if (!groups.Any(g => g.Id == group)) return;
        CurrentGroup = group;
        isolated.Clear();
        if (order.Length == 0)
            order = Ordered();
        foreach (var pin in open.ToArray())
            if (pin.Group == group)
                ShowPin(pin);
            else
                pin.Hide();
    }

    public void ShowAll()
    {
        var stack = order.Concat(open).Distinct().ToArray();
        if (order.Length > 0)
            HideVisible(stack);
        RestoreAfterCapture(stack);
        isolated.Clear();
        order = [];
    }

    public void Gather(PixelPoint point)
    {
        RecoverClicks();
        var monitors = NativeDesktop.EnumerateMonitors();
        var work = (monitors.FirstOrDefault(monitor => monitor.Bounds.Contains(point)) is { Handle: not 0 } match
            ? match : monitors[0]).WorkArea;
        int w = Math.Min(work.Width, 480), h = Math.Min(work.Height, 320);
        int offset = 0;
        foreach (var pin in open.ToArray())
        {
            pin.WindowState = WindowState.Normal;
            pin.Show();
            NativeDesktop.PlaceWindow(new WindowInteropHelper(pin).Handle, new(
                work.X + Math.Min(offset, work.Width - w), work.Y + Math.Min(offset, work.Height - h), w, h));
            offset += 24;
        }
        isolated.Clear();
        order = [];
    }

    public void CloseAll()
    {
        Remember = false;
        foreach (Window window in open.ToArray())
            window.Close();
    }
}
