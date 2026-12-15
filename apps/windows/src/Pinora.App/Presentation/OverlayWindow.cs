using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal enum CaptureAction { Copy, Save, Pin, Edit, Ocr, Scan, Scroll, QuickSave, Upload }

internal sealed partial class OverlayWindow : Window
{
    private readonly SelectionSurface surface;
    private readonly Canvas actions = new() { Visibility = Visibility.Collapsed };
    private readonly Border toolbar;
    private readonly Button copyButton;
    private readonly CaptureAction done;
    private readonly Button size = new();
    private PixelRect region;
    private readonly WrapPanel buttons = new() { Cursor = Cursors.Arrow };
    private readonly RegionFields fields;
    private readonly TextBlock note = new() { Background = SystemColors.WindowBrush,
        Foreground = SystemColors.WindowTextBrush, Padding = new Thickness(6),
        VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    public void Note(string text)
    {
        note.Text = text;
        note.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Replace(BitmapSource image) => surface.Replace(image);
    public void StyleLoupe(Key key)
    {
        if (!loupe.IsValueCreated)
            probes.Children.Add(loupe.Value);
        loupe.Value.StyleKey(key);
    }

    private readonly Lazy<PixelLoupe> loupe;
    private readonly Canvas probes = new() { IsHitTestVisible = false };
    public event Action<Key>? ToolRequested;
    public event Action<Key, ModifierKeys>? AdjustRequested;
    public event Func<PixelRect, bool>? Resized;
    public bool EditingSize => fields.Visibility == Visibility.Visible;

    public OverlayWindow(PixelRect display, BitmapSource image, SelectionMemory? memory = null,
        CapturePreferences? preferences = null)
    {
        preferences ??= new();
        loupe = new(() => new PixelLoupe(preferences.Loupe));
        AlignLeft = preferences.ToolbarAlignment == "left";
        Display = display;
        KeyboardNavigation.SetTabNavigation(buttons, KeyboardNavigationMode.Cycle);
        note.SetResourceReference(TextBlock.BackgroundProperty, "Surface");
        note.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        fields = new RegionFields(memory ?? new(), display);
        Title = Ui.PinoraCapture;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Padding = BorderThickness = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        UseLayoutRounding = true;
        SetValue(AutomationProperties.NameProperty, Title);

        surface = new SelectionSurface(image, display, preferences);
        surface.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            PointerPressed?.Invoke(this, e.ClickCount == 2);
        };
        surface.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Released)
                return;
            var position = e.GetPosition(surface);
            var dpi = VisualTreeHelper.GetDpi(surface);
            var point = new PixelPoint(Display.X + (int)(position.X * dpi.DpiScaleX),
                Display.Y + (int)(position.Y * dpi.DpiScaleY));
            surface.Cursor = new RegionDrag(region, point, Display, GripPixels).Handle switch
            {
                RegionHandle.Move => Cursors.SizeAll,
                RegionHandle.Left or RegionHandle.Right => Cursors.SizeWE,
                RegionHandle.Top or RegionHandle.Bottom => Cursors.SizeNS,
                RegionHandle.Left | RegionHandle.Top or RegionHandle.Right | RegionHandle.Bottom => Cursors.SizeNWSE,
                RegionHandle.Right | RegionHandle.Top or RegionHandle.Left | RegionHandle.Bottom => Cursors.SizeNESW,
                _ => Cursors.Cross
            };
        };
        MouseMove += (_, e) =>
        {
            if (inlineEditor != null) return;
            ToolRequested?.Invoke(Key.None);
            if (e.LeftButton == MouseButtonState.Pressed && IsMouseCaptured)
                PointerMoved?.Invoke();
        };
        surface.MouseWheel += (_, e) =>
        {
            if (!EditingSize && e.Delta != 0)
                ToolRequested?.Invoke(e.Delta > 0 ? Key.Add : Key.Subtract);
        };
        MouseLeftButtonUp += (_, _) =>
        {
            if (IsMouseCaptured)
                PointerReleased?.Invoke();
        };
        LostMouseCapture += (_, _) => PointerLost?.Invoke();
        MouseRightButtonUp += (_, _) => { if (inlineEditor == null) Cancelled?.Invoke(); };
        PreviewKeyDown += HandleKey;

        done = preferences.EditOnDone ? CaptureAction.Edit : CaptureAction.Copy;
        copyButton = ActionButton(preferences.EditOnDone
            ? (Ui.Chinese ? "展开标注栏 (Enter)" : "Show annotation tools (Enter)")
            : (Ui.Chinese ? "完成并复制 (Enter)" : "Done and copy (Enter)"), done, true);

        buttons.Children.Add(preferences.EditOnDone
            ? ActionButton(Ui.Copy + " (C)", CaptureAction.Copy)
            : ActionButton(Ui.AnnotateE, CaptureAction.Edit));
        buttons.Children.Add(ActionButton(Ui.SaveImageS, CaptureAction.Save));
        buttons.Children.Add(ActionButton(Ui.QuickSaveQ, CaptureAction.QuickSave));
        buttons.Children.Add(CommandIcon.StartGroup(ActionButton(Ui.ReadTextLocallyO, CaptureAction.Ocr)));
        buttons.Children.Add(ActionButton(Ui.ReadQRAndBarcodesOfflineB, CaptureAction.Scan));
        buttons.Children.Add(ActionButton(Ui.CaptureAScrollingWindowL, CaptureAction.Scroll));
        buttons.Children.Add(CommandIcon.StartGroup(ActionButton(Ui.PinSelectedImageP, CaptureAction.Pin)));
        buttons.Children.Add(ActionButton(Ui.ReviewBeforeUploadingToMicroBin, CaptureAction.Upload));
        size.Click += (_, _) => ToggleSize();
        CommandIcon.Apply(size, "\uE740", Ui.ExactPositionAndDimensionsG);
        buttons.Children.Add(CommandIcon.StartGroup(size));
        fields.Dismissed += ToggleSize;
        fields.Submitted += box => Resized?.Invoke(box) == true;
        var sample = new Button();
        sample.Click += (_, _) => ToolRequested?.Invoke(Key.M);
        CommandIcon.Apply(sample, "\uE721", Ui.MagnifyMCopyColorFChange);
        if (!preferences.Loupe.Disabled) buttons.Children.Add(sample);
        buttons.Children.Add(copyButton);
        toolbar = ToolbarFrame(new StackPanel { Children = { buttons, fields } });
        toolbar.SizeChanged += (_, e) => PositionToolbar(e.NewSize);
        actions.Children.Add(toolbar);
        Content = new Grid { Children = { surface, note, actions, probes } };
    }

    public void EnableHistory()
    {
        var history = new Button();
        CommandIcon.Apply(history, "\uE81C", Ui.Chinese ? "回放历史截图 (Page Up)" : "Replay recent images (Page Up)");
        history.Click += (_, _) => ToolRequested?.Invoke(Key.PageUp);
        buttons.Children.Insert(buttons.Children.Count - 1, history);
    }

    public PixelRect Display { get; }
    public event Action<OverlayWindow, bool>? PointerPressed;
    public event Action? PointerMoved;
    public event Action? PointerReleased;
    public event Action? PointerLost;
    public event Action? Cancelled;
    public event Action<CaptureAction>? Confirmed;

    public void ShowOnDisplay()
    {
        Opacity = 0;
        // Set the final bounds in physical coordinates before the first visible paint.
        Show();
        NativeDesktop.PlaceWindow(new WindowInteropHelper(this).Handle, Display);
        // A cross-monitor WM_DPICHANGED can replace the requested bounds with a scaled suggestion.
        // Lay out the client using the destination scale before the first visible frame.
        var dpi = VisualTreeHelper.GetDpi(this);
        Width = Display.Width / dpi.DpiScaleX;
        Height = Display.Height / dpi.DpiScaleY;
        NativeDesktop.PlaceWindow(new WindowInteropHelper(this).Handle, Display);
        UpdateLayout();
        // The initial move to this display may itself change the window DPI.
        // A newly mounted loupe image can raise a routed DPI event of its own.
        DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this))
                Cancelled?.Invoke();
        };
        Opacity = 1;
    }

    public void PreviewWindow(PixelRect box) => surface.Update(box, true);

    public void RenderSelection(PixelRect selection)
    {
        region = selection;
        surface.Update(selection);
    }

    public int GripPixels => (int)Math.Ceiling(6 * VisualTreeHelper.GetDpi(this).DpiScaleX);

    public void HideActions()
    {
        buttons.Visibility = Visibility.Visible;
        actions.Visibility = fields.Visibility = Visibility.Collapsed;
    }

    public void Probe(CapturedFrame frame, PixelPoint point, SampleFormat format, bool copy)
    {
        if (!Display.Contains(point))
        {
            HideProbe();
            return;
        }
        if (!loupe.IsValueCreated)
            probes.Children.Add(loupe.Value);
        loupe.Value.Sample(frame, point, format, VisualTreeHelper.GetDpi(this), RenderSize);
        if (copy)
            loupe.Value.Copy();
    }

    public void HideProbe()
    {
        if (loupe.IsValueCreated)
            loupe.Value.Visibility = Visibility.Collapsed;
    }

    internal void ToggleSize()
    {
        fields.Visibility = EditingSize ? Visibility.Collapsed : Visibility.Visible;
        buttons.Visibility = EditingSize ? Visibility.Collapsed : Visibility.Visible;
        if (EditingSize)
            fields.Populate(region);
        ShowActions(region);
        if (EditingSize)
            fields.FocusFirst();
    }

    private bool AlignLeft { get; }

    internal static Border ToolbarFrame(FrameworkElement content)
    {
        var toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(252, 253, 252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 216, 207)),
            CornerRadius = new CornerRadius(13),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
                { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = .16 },
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = content
            }
        };
        toolbar.SetResourceReference(Border.BackgroundProperty, "Surface");
        toolbar.SetResourceReference(Border.BorderBrushProperty, "Outline");
        toolbar.Cursor = Cursors.Arrow;
        return toolbar;
    }

    internal static double ToolbarLeft(Rect visible, double width, double available, bool alignLeft) =>
        Math.Clamp(alignLeft ? visible.Left : visible.Right - width, 0, Math.Max(0, available - width));

    public void ShowActions(PixelRect selection)
    {
        RenderSelection(selection);
        CommandIcon.Describe(size, $"{Ui.ExactPositionAndDimensionsG} · {selection.X}, {selection.Y}   {selection.Width} × {selection.Height} px\n{Ui.PreviousRegionNextRegion}");
        toolbar.MaxWidth = ActualWidth;
        toolbar.MaxHeight = ActualHeight;
        toolbar.Measure(RenderSize);
        PositionToolbar(toolbar.DesiredSize);
        actions.Visibility = Visibility.Visible;
        Activate();
        if (!EditingSize)
            copyButton.Focus();
    }

    private void PositionToolbar(Size measured)
    {
        if (region.IsEmpty) return;
        double width = measured.Width, height = measured.Height;
        Rect visible = DisplayProjection.ToLocalDips(Display, region, VisualTreeHelper.GetDpi(this));
        double below = visible.Bottom + 8;
        double above = visible.Top - height - 8;
        Canvas.SetLeft(toolbar, toolbarPosition is { } manual
            ? Math.Clamp(manual.X, 0, Math.Max(0, ActualWidth - width))
            : ToolbarLeft(visible, width, ActualWidth, AlignLeft));
        Canvas.SetTop(toolbar, Math.Clamp(toolbarPosition?.Y ?? (below + height <= ActualHeight ? below : above),
            0, Math.Max(0, ActualHeight - height)));
    }

    private Button ActionButton(string accessibleName, CaptureAction action, bool primary = false)
    {
        Button button = new();
        var glyph = action switch
        {
            CaptureAction.Copy => "\uE8C8",
            CaptureAction.Edit => "\uE70F",
            CaptureAction.Save => "\uE74E",
            CaptureAction.QuickSave => "\uE896",
            CaptureAction.Ocr => "\uE8D2",
            CaptureAction.Scan => "\uE8FE",
            CaptureAction.Scroll => "\uE74B",
            CaptureAction.Pin => "\uE718",
            CaptureAction.Upload => "\uE898",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        CommandIcon.Apply(button, primary ? "\uE73E" : glyph, accessibleName);
        if (primary)
            CommandIcon.MakePrimary(button);
        button.Click += (_, _) => Confirmed?.Invoke(action);
        return button;
    }

    internal static bool AcceptShortcut(Key key, ModifierKeys modifiers) => modifiers switch
    {
        ModifierKeys.None => true,
        ModifierKeys.Shift => key is Key.R or Key.Left or Key.Right or Key.Up or Key.Down,
        ModifierKeys.Control => key is Key.A or Key.C or Key.S or Key.T or Key.F6
            or Key.Left or Key.Right or Key.Up or Key.Down,
        ModifierKeys.Control | ModifierKeys.Shift => key is Key.S or Key.Left or Key.Right or Key.Up or Key.Down,
        _ => false
    };

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var key = ShortcutKeys.EventKey(e);
        if (inlineEditor != null)
        {
            inlineEditor.InlineKey(e);
            return;
        }
        var modifiers = Keyboard.Modifiers;
        if (EditingSize && e.Key == Key.ImeProcessed) return;
        if (!AcceptShortcut(key, modifiers)) return;
        if (EditingSize)
        {
            if (key == Key.Escape || key == Key.G && Keyboard.FocusedElement is not TextBox)
                ToggleSize();
            else if (key == Key.Enter && Keyboard.FocusedElement is TextBox)
                fields.Apply();
            else
                return;
            e.Handled = true;
            return;
        }

        if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.D ||
            key == Key.A && modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat || key is Key.Left or Key.Right or Key.Up or Key.Down)
                AdjustRequested?.Invoke(key, modifiers);
            return;
        }
        if (key == Key.R && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ToolRequested?.Invoke(modifiers == ModifierKeys.Shift ? Key.OemPeriod : Key.OemComma);
            return;
        }
        if (e.Key == Key.System && e.SystemKey == Key.F10)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ToolRequested?.Invoke(Key.F10);
            return;
        }
        if (key is Key.PageUp or Key.Back or Key.M or Key.F2 or Key.F3 or Key.OemComma or Key.OemPeriod or Key.W or Key.U
            or Key.F5 or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.Add or Key.Subtract)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ToolRequested?.Invoke(key);
            return;
        }
        if (key == Key.G && actions.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            ToggleSize();
            return;
        }
        if (key == Key.Escape)
        {
            e.Handled = true;
            Cancelled?.Invoke();
            return;
        }

        if (actions.Visibility != Visibility.Visible)
            return;

        CaptureAction? action = key switch
        {
            Key.Enter => done,
            Key.C => CaptureAction.Copy,
            Key.E => CaptureAction.Edit,
            Key.L => CaptureAction.Scroll,
            Key.B => CaptureAction.Scan,
            Key.O => CaptureAction.Ocr,
            Key.Q => CaptureAction.QuickSave,
            Key.S when modifiers == (ModifierKeys.Control | ModifierKeys.Shift) => CaptureAction.QuickSave,
            Key.S => CaptureAction.Save,
            Key.P => CaptureAction.Pin,
            Key.T when modifiers == ModifierKeys.Control => CaptureAction.Pin,
            _ => null
        };
        if (action.HasValue && (key != Key.Enter || Keyboard.FocusedElement == copyButton))
        {
            e.Handled = true;
            if (!e.IsRepeat)
                Confirmed?.Invoke(action.Value);
        }
    }
}
