using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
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

    internal HistoryReplay(IReadOnlyList<RecentImage> entries, CommandKeyState? commandKeys = null,
        CapturePreferences? preferences = null)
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
        string? captureKey = preferences?.Shortcut?.ToString();
        string? pinKey = preferences?.PinShortcut?.ToString();
        bool zh = Ui.Chinese;
        Button Add(string id, string icon, string label, Action command, params string[] shortcuts)
        {
            var button = new Button();
            var keys = shortcuts.Where(key => key != captureKey && key != pinKey).ToArray();
            string help = keys.Length == 0 ? label : $"{label} ({string.Join(" / ", keys)})";
            if (id == "Copy") help += zh
                ? "\nEnter 执行当前按钮的操作，未聚焦按钮时复制。"
                : "\nEnter activates the focused button. It copies when no button has focus.";
            CommandIcon.ApplyAction(button, icon, label, help);
            AutomationProperties.SetAutomationId(button, "Replay" + id);
            AutomationProperties.SetAcceleratorKey(button, keys.FirstOrDefault() ?? "");
            button.Click += (_, _) => command();
            bar.Children.Add(button);
            return button;
        }
        Add("Return", "\uE72B", zh ? "返回选区" : "Return to selection", Close, "Esc");
        older = Add("Older", "\uE76B", zh ? "更早的图片" : "Older image",
            () => Move(1), "Page Up", zh ? "逗号键" : "comma");
        newer = Add("Newer", "\uE76C", zh ? "较新的图片" : "Newer image",
            () => Move(-1), "Page Down", zh ? "句号键" : "period");
        Add("Whole", "\uE73A", zh ? "整张图片" : "Whole image", ResetArea, "Ctrl+A");
        Add("Edit", "\uE70F", zh ? "标注" : "Annotate", () => Choose(CaptureAction.Edit), "E");
        Add("Save", "\uE74E", zh ? "另存为" : "Save as", () => Choose(CaptureAction.Save), "S", "Ctrl+S");
        Add("QuickSave", "\uE896", zh ? "快速保存" : "Quick save",
            () => Choose(CaptureAction.QuickSave), "Q", "Ctrl+Shift+S");
        Add("Pin", "\uE718", zh ? "贴图" : "Pin", () => Choose(CaptureAction.Pin), "P", "Ctrl+T");
        Add("Ocr", "\uE8D2", zh ? "本机识别文字" : "Read text locally", () => Choose(CaptureAction.Ocr), "O");
        Add("Scan", "\uE74C", zh ? "离线识别二维码和条码" : "Read QR codes and barcodes offline",
            () => Choose(CaptureAction.Scan), "B");
        Add("Copy", "\uE8C8", zh ? "复制当前范围" : "Copy current selection", () => Choose(CaptureAction.Copy), "C", "Ctrl+C");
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
        commandKeys ??= new();
        commandKeys.Attach(this);
        PreviewKeyDown += (_, e) =>
        {
            bool repeat = commandKeys.IsRepeat(e);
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
