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

internal sealed class OverlayWindow : Window
{
    private readonly SelectionSurface surface;
    private readonly Canvas actions = new() { Visibility = Visibility.Collapsed };
    private readonly Border toolbar;
    private readonly Button copyButton;
    private readonly TextBlock dimensions = new() { Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center, Foreground = SystemColors.WindowTextBrush };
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

    private readonly Lazy<PixelLoupe> loupe = new();
    private readonly Canvas probes = new() { IsHitTestVisible = false };
    public event Action<Key>? ToolRequested;
    public event Func<PixelRect, bool>? Resized;
    public bool EditingSize => fields.Visibility == Visibility.Visible;

    public OverlayWindow(PixelRect display, BitmapSource image, SelectionMemory? memory = null)
    {
        Display = display;
        fields = new RegionFields(memory ?? new(), display);
        Title = Ui.PinoraCapture;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        UseLayoutRounding = true;
        SetValue(AutomationProperties.NameProperty, Title);

        surface = new SelectionSurface(image, display);
        surface.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            PointerPressed?.Invoke(this);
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
            ToolRequested?.Invoke(Key.None);
            if (e.LeftButton == MouseButtonState.Pressed && IsMouseCaptured)
                PointerMoved?.Invoke();
        };
        MouseLeftButtonUp += (_, _) =>
        {
            if (IsMouseCaptured)
                PointerReleased?.Invoke();
        };
        LostMouseCapture += (_, _) => PointerLost?.Invoke();
        MouseRightButtonUp += (_, _) => Cancelled?.Invoke();
        PreviewKeyDown += HandleKey;

        copyButton = ActionButton(Ui.Copy, Ui.CopySelectedImageEnter, CaptureAction.Copy);
        buttons.Children.Add(dimensions);
        buttons.Children.Add(copyButton);
        buttons.Children.Add(ActionButton(Ui.Edit, Ui.AnnotateE, CaptureAction.Edit));
        buttons.Children.Add(ActionButton(Ui.Save, Ui.SaveImageS, CaptureAction.Save));
        buttons.Children.Add(ActionButton(Ui.QuickSave, Ui.QuickSaveQ, CaptureAction.QuickSave));
        buttons.Children.Add(ActionButton("OCR", Ui.ReadTextLocallyO, CaptureAction.Ocr));
        buttons.Children.Add(ActionButton(Ui.Scan, Ui.ReadQRAndBarcodesOfflineB, CaptureAction.Scan));
        buttons.Children.Add(ActionButton(Ui.Scroll, Ui.CaptureAScrollingWindowL, CaptureAction.Scroll));
        buttons.Children.Add(ActionButton(Ui.Pin, Ui.PinSelectedImageP, CaptureAction.Pin));
        buttons.Children.Add(ActionButton(Ui.UploadDialog, Ui.ReviewBeforeUploadingToMicroBin, CaptureAction.Upload));
        var size = new Button { Content = Ui.Size, ToolTip = Ui.ExactPositionAndDimensionsG, Margin = new Thickness(2), Padding = new Thickness(8, 5, 8, 5) };
        size.Click += (_, _) => ToggleSize();
        SetIcon(size, "\uE740", Ui.Size);
        buttons.Children.Add(size);
        fields.Dismissed += ToggleSize;
        fields.Submitted += box => Resized?.Invoke(box) == true;
        var sample = new Button { Content = Ui.Loupe, ToolTip = Ui.MagnifyMCopyColorFChange,
            Margin = new Thickness(2), Padding = new Thickness(8, 5, 8, 5) };
        sample.Click += (_, _) => ToolRequested?.Invoke(Key.M);
        SetIcon(sample, "\uE721", Ui.Loupe);
        buttons.Children.Add(sample);
        toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(252, 253, 252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 216, 207)),
            CornerRadius = new CornerRadius(9),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
                { BlurRadius = 9, ShadowDepth = 3, Direction = 270, Opacity = .2 },
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = new StackPanel { Children = { buttons, fields } }
        };
        actions.Children.Add(toolbar);
        Content = new Grid { Children = { surface, note, actions, probes } };
    }

    public PixelRect Display { get; }
    public event Action<OverlayWindow>? PointerPressed;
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
        // The initial move to this display may itself change the window DPI.
        DpiChanged += (_, _) => Cancelled?.Invoke();
        Opacity = 1;
    }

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

    private void ToggleSize()
    {
        fields.Visibility = EditingSize ? Visibility.Collapsed : Visibility.Visible;
        buttons.Visibility = EditingSize ? Visibility.Collapsed : Visibility.Visible;
        if (EditingSize)
            fields.Populate(region);
        ShowActions(region);
        if (EditingSize)
            fields.FocusFirst();
    }

    public void ShowActions(PixelRect selection)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        dimensions.Text = $"{selection.X}, {selection.Y}   {selection.Width} × {selection.Height} px";
        dimensions.ToolTip = Ui.PreviousRegionNextRegion;
        toolbar.MaxWidth = ActualWidth;
        toolbar.Measure(new Size(ActualWidth, double.PositiveInfinity));
        double width = toolbar.DesiredSize.Width;
        double height = toolbar.DesiredSize.Height;
        Rect visible = DisplayProjection.ToLocalDips(Display, selection, dpi);
        double left = visible.Right - width;
        double below = visible.Bottom + 8;
        double above = visible.Top - height - 8;
        Canvas.SetLeft(toolbar, Math.Clamp(left, 0, Math.Max(0, ActualWidth - width)));
        Canvas.SetTop(toolbar, Math.Clamp(below + height <= ActualHeight ? below : above,
            0, Math.Max(0, ActualHeight - height)));
        actions.Visibility = Visibility.Visible;
        Activate();
        if (!EditingSize)
            copyButton.Focus();
    }

    private static void SetIcon(Button button, string glyph, string name, bool showName = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 16, VerticalAlignment = VerticalAlignment.Center
        });
        if (showName)
            row.Children.Add(new TextBlock { Text = name, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        button.Content = row;
        button.MinWidth = 34;
        button.Height = 34;
        button.Padding = new Thickness(8, 0, 8, 0);
        button.BorderThickness = new Thickness(0);
        button.Margin = new Thickness(1);
        AutomationProperties.SetName(button, button.ToolTip as string ?? name);
        ToolTipService.SetInitialShowDelay(button, 250);
    }

    private Button ActionButton(string caption, string accessibleName, CaptureAction action)
    {
        Button button = new()
        {
            ToolTip = accessibleName
        };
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
        SetIcon(button, glyph, caption, action is CaptureAction.Copy or CaptureAction.Edit or CaptureAction.Pin or CaptureAction.Ocr);
        if (action == CaptureAction.Copy)
            button.SetResourceReference(StyleProperty, "Primary");
        button.Click += (_, _) => Confirmed?.Invoke(action);
        return button;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (EditingSize)
        {
            if (e.Key == Key.Escape || e.Key == Key.G && Keyboard.FocusedElement is not TextBox)
                ToggleSize();
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox)
                fields.Apply();
            else
                return;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.System && e.SystemKey == Key.F10)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ToolRequested?.Invoke(Key.F10);
            return;
        }
        if (e.Key is Key.M or Key.F2 or Key.F3 or Key.OemComma or Key.OemPeriod or Key.W or Key.U
            or Key.F5 or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.Add or Key.Subtract)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ToolRequested?.Invoke(e.Key);
            return;
        }
        if (e.Key == Key.G && actions.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            ToggleSize();
            return;
        }
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Cancelled?.Invoke();
            return;
        }

        if (actions.Visibility != Visibility.Visible)
            return;

        CaptureAction? action = e.Key switch
        {
            Key.Enter or Key.C => CaptureAction.Copy,
            Key.E => CaptureAction.Edit,
            Key.L => CaptureAction.Scroll,
            Key.B => CaptureAction.Scan,
            Key.O => CaptureAction.Ocr,
            Key.Q => CaptureAction.QuickSave,
            Key.S => CaptureAction.Save,
            Key.P => CaptureAction.Pin,
            _ => null
        };
        if (action.HasValue && (e.Key != Key.Enter || Keyboard.FocusedElement == copyButton))
        {
            e.Handled = true;
            Confirmed?.Invoke(action.Value);
        }
    }
}
