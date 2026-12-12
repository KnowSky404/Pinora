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

internal enum CaptureAction { Copy, Save, Pin, Edit, Ocr }

internal sealed class OverlayWindow : Window
{
    private readonly SelectionSurface surface;
    private readonly Canvas actions = new() { Visibility = Visibility.Collapsed };
    private readonly Border toolbar;
    private readonly Button copyButton;

    public OverlayWindow(PixelRect display, BitmapSource image)
    {
        Display = display;
        Title = "Pinora capture";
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
        MouseMove += (_, e) =>
        {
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

        copyButton = ActionButton("Copy", "Copy selected image (Enter)", CaptureAction.Copy);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Arrow };
        buttons.Children.Add(copyButton);
        buttons.Children.Add(ActionButton("Edit", "Annotate (E)", CaptureAction.Edit));
        buttons.Children.Add(ActionButton("Save", "Save image (S)", CaptureAction.Save));
        buttons.Children.Add(ActionButton("OCR", "Read text locally (O)", CaptureAction.Ocr));
        buttons.Children.Add(ActionButton("Pin", "Pin selected image (P)", CaptureAction.Pin));
        toolbar = new Border
        {
            Background = SystemColors.WindowBrush,
            BorderBrush = SystemColors.ActiveBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = buttons
        };
        actions.Children.Add(toolbar);
        Content = new Grid { Children = { surface, actions } };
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

    public void RenderSelection(PixelRect selection) => surface.Update(selection);

    public int GripPixels => (int)Math.Ceiling(6 * VisualTreeHelper.GetDpi(this).DpiScaleX);

    public void HideActions() => actions.Visibility = Visibility.Collapsed;

    public void ShowActions(PixelRect selection)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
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
        copyButton.Focus();
    }

    private Button ActionButton(string caption, string accessibleName, CaptureAction action)
    {
        Button button = new()
        {
            Content = caption,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(2),
            ToolTip = accessibleName
        };
        AutomationProperties.SetName(button, accessibleName);
        button.Click += (_, _) => Confirmed?.Invoke(action);
        return button;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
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
            Key.O => CaptureAction.Ocr,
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
