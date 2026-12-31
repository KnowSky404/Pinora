using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

// The canvas uses source pixels. Viewbox transforms only the view and pointer coordinates.
internal sealed class HistoryReplay : Window
{
    private readonly IReadOnlyList<RecentImage> entries;
    private readonly Image view = new() { Stretch = Stretch.Fill, Cursor = Cursors.Cross };
    private readonly Canvas canvas = new();
    private readonly TextBlock info = new() { Margin = new Thickness(6), TextAlignment = TextAlignment.Center };
    private readonly Border outline = new() { BorderBrush = Brushes.DeepSkyBlue, IsHitTestVisible = false };
    private readonly Button older, newer;
    private PixelPoint origin;
    internal int Index { get; private set; }
    internal BitmapSource SourceImage => entries[Index].Image;
    internal PixelRect Area { get; private set; }
    internal CaptureAction? Choice { get; private set; }

    internal HistoryReplay(IReadOnlyList<RecentImage> entries)
    {
        if (entries.Count == 0) throw new ArgumentException(nameof(entries));
        this.entries = entries;
        SetResourceReference(StyleProperty, "Dialog");
        Title = Ui.Chinese ? "历史截图回放 · 拖动选取局部" : "Capture history · Drag to crop";
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 1080;
        Height = 760;
        DialogLayout.Track(this);
        var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        Button Add(string icon, string label, Action command)
        {
            var button = new Button();
            CommandIcon.Apply(button, icon, label);
            button.Click += (_, _) => command();
            bar.Children.Add(button);
            return button;
        }
        Add("\uE72B", Ui.Chinese ? "返回选区 (Esc)" : "Return to selection (Esc)", Close);
        older = Add("\uE76B", Ui.Chinese ? "更早 (Page Up)" : "Older (Page Up)", () => Move(1));
        newer = Add("\uE76C", Ui.Chinese ? "更新 (Page Down)" : "Newer (Page Down)", () => Move(-1));
        Add("\uE73A", Ui.Chinese ? "整张图片 (Ctrl+A)" : "Whole image (Ctrl+A)", ResetArea);
        Add("\uE70F", Ui.AnnotateE, () => Choose(CaptureAction.Edit));
        Add("\uE74E", Ui.SaveImageS, () => Choose(CaptureAction.Save));
        Add("\uE896", Ui.QuickSaveQ, () => Choose(CaptureAction.QuickSave));
        Add("\uE718", Ui.PinSelectedImageP, () => Choose(CaptureAction.Pin));
        Add("\uE8D2", Ui.ReadTextLocallyO, () => Choose(CaptureAction.Ocr));
        Add("\uE74C", Ui.ReadQRAndBarcodesOfflineB, () => Choose(CaptureAction.Scan));
        Add("\uE8C8", Ui.CopySelectedImageEnter, () => Choose(CaptureAction.Copy));
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(info, Dock.Top);
        canvas.Children.Add(view);
        canvas.Children.Add(outline);
        Content = new DockPanel { Margin = new Thickness(12), Children =
            { bar, info, new Viewbox { Child = canvas, Margin = new Thickness(0, 0, 0, 8) } } };
        PixelPoint Point(MouseEventArgs e)
        {
            var p = e.GetPosition(view);
            return new(Math.Clamp((int)p.X, 0, SourceImage.PixelWidth - 1),
                Math.Clamp((int)p.Y, 0, SourceImage.PixelHeight - 1));
        }
        view.MouseLeftButtonDown += (_, e) =>
        {
            if (view.CaptureMouse()) origin = Point(e);
        };
        view.MouseMove += (_, e) => { if (view.IsMouseCaptured) Select(origin, Point(e)); };
        view.MouseLeftButtonUp += (_, e) =>
        {
            if (!view.IsMouseCaptured) return;
            Select(origin, Point(e));
            view.ReleaseMouseCapture();
        };
        // WPF clears IsRepeat on any key-up, even when only Ctrl was released.
        // A rejected chord must not turn into a bare command while its key is held.
        var heldCommands = new HashSet<Key>();
        Activated += (_, _) => heldCommands.RemoveWhere(Keyboard.IsKeyUp);
        PreviewKeyUp += (_, e) => heldCommands.Remove(ShortcutKeys.EventKey(e));
        PreviewKeyDown += (_, e) =>
        {
            bool repeat = e.IsRepeat;
            var key = ShortcutKeys.EventKey(e);
            if (key is Key.Enter or Key.Space or Key.C or Key.E or Key.S or Key.Q or Key.P or Key.T or Key.O or Key.B)
                repeat |= !heldCommands.Add(key);
            if (e.Key is Key.Tab or Key.System or Key.ImeProcessed or Key.DeadCharProcessed) return;
            var modifiers = Keyboard.Modifiers;
            if (e.Key is Key.Enter or Key.Space)
            {
                // Block activation before WPF can forward these keys to a focused button.
                if (repeat || modifiers != ModifierKeys.None || view.IsMouseCaptured)
                {
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Space || Keyboard.FocusedElement is Button) return;
            }
            if ((modifiers & (ModifierKeys.Windows | ModifierKeys.Alt)) != 0) return;
            e.Handled = true;
            if (repeat) return;
            switch (e.Key, modifiers)
            {
                case (Key.Escape, ModifierKeys.None): Close(); break;
                case (Key.PageUp or Key.OemComma, ModifierKeys.None): Move(1); break;
                case (Key.PageDown or Key.OemPeriod, ModifierKeys.None): Move(-1); break;
                case (Key.A, ModifierKeys.Control): ResetArea(); break;
                case (Key.Enter, ModifierKeys.None):
                case (Key.C, ModifierKeys.None or ModifierKeys.Control): Choose(CaptureAction.Copy); break;
                case (Key.E, ModifierKeys.None): Choose(CaptureAction.Edit); break;
                case (Key.S, ModifierKeys.None or ModifierKeys.Control): Choose(CaptureAction.Save); break;
                case (Key.S, ModifierKeys.Control | ModifierKeys.Shift):
                case (Key.Q, ModifierKeys.None): Choose(CaptureAction.QuickSave); break;
                case (Key.T, ModifierKeys.Control):
                case (Key.P, ModifierKeys.None): Choose(CaptureAction.Pin); break;
                case (Key.O, ModifierKeys.None): Choose(CaptureAction.Ocr); break;
                case (Key.B, ModifierKeys.None): Choose(CaptureAction.Scan); break;
                default: e.Handled = false; break;
            }
        };
        Move(0);
    }

    internal void Move(int delta)
    {
        int next = Index + delta;
        if (next < 0 || next >= entries.Count || view.IsMouseCaptured) return;
        Index = next;
        older.IsEnabled = Index < entries.Count - 1;
        newer.IsEnabled = Index > 0;
        view.Source = SourceImage;
        canvas.Width = view.Width = SourceImage.PixelWidth;
        canvas.Height = view.Height = SourceImage.PixelHeight;
        ResetArea();
    }

    private void ResetArea() => Select(default, new(SourceImage.PixelWidth - 1, SourceImage.PixelHeight - 1));

    internal void Select(PixelPoint start, PixelPoint end)
    {
        Area = PixelRect.FromPointerDrag(start, end);
        Canvas.SetLeft(outline, Area.X);
        Canvas.SetTop(outline, Area.Y);
        outline.Width = Area.Width;
        outline.Height = Area.Height;
        outline.BorderThickness = new Thickness(Math.Max(1, Math.Max(canvas.Width, canvas.Height) / 500));
        info.Text = $"{Index + 1} / {entries.Count}    ·    {entries[Index].Timestamp}    ·    {Area.Width} × {Area.Height} px";
    }

    private void Choose(CaptureAction action)
    {
        if (view.IsMouseCaptured) return;
        Choice = action;
        Close();
    }

    internal static BitmapSource Crop(BitmapSource source, PixelRect area) =>
        area == new PixelRect(0, 0, source.PixelWidth, source.PixelHeight) ? source : PinRegion.Extract(source, area);
}
