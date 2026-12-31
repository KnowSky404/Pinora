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
    private readonly CommandKeyState commandKeys;
    private readonly Canvas actions = new() { Visibility = Visibility.Collapsed };
    private readonly Border toolbar;
    private readonly Button defaultButton;
    // Enter can start the preferred tool even when that action lives in a menu.
    private UIElement DefaultTarget => defaultButton.IsVisible ? defaultButton : buttons;
    private readonly CaptureAction done;
    private readonly string? windowHint;
    private readonly string selectionHint;
    private bool guidancePaused;
    private readonly Button size = new();
    private PixelRect region;
    private readonly ToolbarStrip buttons = new() { Cursor = Cursors.Arrow };
    private readonly RegionFields fields;
    private string sessionNote = "";
    private readonly TextBlock note = new() { Background = SystemColors.WindowBrush,
        Foreground = SystemColors.WindowTextBrush, Padding = new Thickness(6), TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    public void Note(string text)
    {
        sessionNote = text;
        ShowNote(text);
    }

    internal void WarnSelection(string text) => ShowNote(text);

    private void ShowNote(string text)
    {
        note.Text = text;
        note.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
        PositionNote();
    }

    private void PositionNote()
    {
        if (note.Visibility != Visibility.Visible)
        {
            surface.ReserveNotice(default);
            return;
        }
        bool bottom = actions.IsVisible && toolbarBounds.Y < ActualHeight / 2;
        note.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        surface.ReserveNotice(new((ActualWidth - note.ActualWidth) / 2, bottom ? ActualHeight - note.ActualHeight : 0,
            note.ActualWidth, note.ActualHeight));
    }

    public void Replace(BitmapSource image) => surface.Replace(image);
    private readonly Lazy<PixelLoupe> loupe;
    private readonly Canvas probes = new() { IsHitTestVisible = false };
    public event Action<Key>? ToolRequested;
    public event Action<Key, ModifierKeys>? AdjustRequested;
    public event Func<PixelRect, bool>? Resized;
    public bool EditingSize => fields.Visibility == Visibility.Visible;

    public OverlayWindow(PixelRect display, BitmapSource image, SelectionMemory? memory = null,
        CapturePreferences? preferences = null, CommandKeyState? commandKeys = null)
    {
        preferences ??= new();
        this.commandKeys = commandKeys ?? new();
        this.commandKeys.Attach(this);
        toolbarPreferences = preferences.EffectiveToolbar;
        loupeSettings = preferences.Loupe;
        loupe = new(() => new PixelLoupe(loupeSettings));
        AlignLeft = preferences.ToolbarAlignment == "left";
        Display = display;
        KeyboardNavigation.SetTabNavigation(buttons, KeyboardNavigationMode.Cycle);
        note.SetResourceReference(TextBlock.BackgroundProperty, "Surface");
        note.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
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
        note.SizeChanged += (_, _) => PositionNote();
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
            if (inlineEditor != null || CaptureMenuOpen) return;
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
        bool zh = Ui.Chinese;
        if (preferences.SmartWindowSelection)
            windowHint = zh ? "单击选窗口 · 拖动框选" : "Click to select window · Drag for a region";
        // Bare Enter, E and C follow HandleKey. Global letter and Enter bindings require modifiers.
        selectionHint = done == CaptureAction.Copy
            ? (zh ? "Enter 复制 · E 标注" : "Enter to copy · E to annotate")
            : (zh ? "Enter 标注 · C 复制" : "Enter to annotate · C to copy");
        defaultButton = BuildCaptureBar(!preferences.Loupe.Disabled);
        defaultButton.IsKeyboardFocusedChanged += (_, _) => RefreshGuidance();
        defaultButton.IsVisibleChanged += (_, _) => RefreshGuidance();
        buttons.IsKeyboardFocusedChanged += (_, _) => RefreshGuidance();
        IsEnabledChanged += (_, _) => RefreshGuidance();
        buttons.IsVisibleChanged += (_, _) => RefreshGuidance();
        MoreMenu.Opened += (_, _) => RefreshGuidance();
        MoreMenu.Closed += (_, _) => RefreshGuidance();
        LoupeMenu.Opened += (_, _) => RefreshGuidance();
        LoupeMenu.Closed += (_, _) => RefreshGuidance();
        fields.Dismissed += ToggleSize;
        fields.Submitted += box => Resized?.Invoke(box) == true;
        toolbar = ToolbarFrame(new StackPanel { Children = { buttons, fields } });
        AutomationProperties.SetAutomationId(toolbar, "CaptureToolbar");
        toolbar.SizeChanged += (_, e) => PositionToolbar(e.NewSize);
        SizeChanged += (_, e) =>
        {
            PositionNote();
            if (!e.WidthChanged || !actions.IsVisible || EditingSize || inlineEditor != null) return;
            CloseCaptureMenus();
            toolbar.MaxWidth = ActualWidth;
            LayoutCaptureBar();
        };
        actions.Children.Add(toolbar);
        Content = new Grid { Children = { surface, note, actions, probes } };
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
        var handle = new WindowInteropHelper(this).EnsureHandle();
        bool cloaked = NativeDesktop.PrepareOverlay(handle);
        if (!cloaked) Opacity = 0;
        NativeDesktop.PlaceWindow(handle, Display);
        var dpi = VisualTreeHelper.GetDpi(this);
        Width = Display.Width / dpi.DpiScaleX;
        Height = Display.Height / dpi.DpiScaleY;
        if (cloaked)
        {
            void Reveal(object? sender, EventArgs e)
            {
                ContentRendered -= Reveal;
                if (new WindowInteropHelper(this).Handle == handle && !NativeDesktop.CloakOverlay(handle, false))
                    Cancelled?.Invoke();
            }
            ContentRendered += Reveal;
        }
        Show();
        // WPF can apply a scaled rectangle when showing a window on another display.
        if (PinDesktop.Bounds(handle) != Display) NativeDesktop.PlaceWindow(handle, Display);
        UpdateLayout();
        // The initial move to this display may itself change the window DPI.
        // A newly mounted loupe image can raise a routed DPI event of its own.
        DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this))
                Cancelled?.Invoke();
        };
        if (!cloaked) Opacity = 1;
    }

    internal void PauseGuidance(bool paused)
    {
        guidancePaused = paused;
        RefreshGuidance();
    }

    private void RefreshGuidance()
    {
        string? hint = null;
        if (!guidancePaused && IsEnabled && !CaptureMenuOpen && !EditingSize && inlineEditor == null)
        {
            if (surface.Previewing && !loupeEnabled)
                hint = windowHint;
            else if (actions.IsVisible && buttons.IsVisible && region.Area <= CapturedFrame.MaxPixels &&
                Keyboard.FocusedElement == DefaultTarget)
                hint = selectionHint;
        }
        SetGuidance(hint);
    }

    private void SetGuidance(string? hint)
    {
        // Expose the current action, never the dimensions or any captured content.
        // A tight viewport may show only the size. The shortcut remains available.
        if (AutomationProperties.GetHelpText(this) != (hint ?? ""))
            AutomationProperties.SetHelpText(this, hint ?? "");
        surface.SetGuidance(hint);
    }

    public void PreviewWindow(PixelRect box)
    {
        surface.Update(box, true);
        RefreshGuidance();
    }

    public void RenderSelection(PixelRect selection)
    {
        region = selection;
        surface.Update(selection);
        if (actions.IsVisible) RefreshGuidance();
        else SetGuidance(null);
    }

    public int GripPixels => (int)Math.Ceiling(6 * VisualTreeHelper.GetDpi(this).DpiScaleX);

    public void HideActions()
    {
        buttons.Visibility = Visibility.Visible;
        actions.Visibility = fields.Visibility = Visibility.Collapsed;
        if (note.Text != sessionNote) ShowNote(sessionNote);
        else PositionNote();
        CloseCaptureMenus();
        surface.ReserveToolbar(default);
        SetGuidance(null);
    }

    public void Probe(CapturedFrame frame, PixelPoint point, SampleFormat format, Action<string>? copy)
    {
        if (!loupe.IsValueCreated)
            probes.Children.Add(loupe.Value);
        loupe.Value.Sample(frame, point, format, VisualTreeHelper.GetDpi(this), RenderSize);
        if (copy != null)
            loupe.Value.Copy(copy);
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
            Background = new SolidColorBrush(Color.FromRgb(255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(216, 220, 224)),
            CornerRadius = new CornerRadius(14),
            Effect = SystemParameters.HighContrast ? null : new System.Windows.Media.Effects.DropShadowEffect
                { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = .18 },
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
        toolbar.SetResourceReference(Border.BackgroundProperty, "ToolbarSurface");
        toolbar.SetResourceReference(Border.BorderBrushProperty, "ToolbarRule");
        toolbar.Cursor = Cursors.Arrow;
        return toolbar;
    }

    internal static double ToolbarLeft(Rect visible, double width, double available, bool alignLeft) =>
        CaptureChromeLayout.ToolbarLeft(visible.Left, visible.Right, width, available, alignLeft);

    public void ShowActions(PixelRect selection)
    {
        RenderSelection(selection);
        CommandIcon.DescribeAction(size, $"{Ui.ExactPositionAndDimensionsG} · {selection.X}, {selection.Y}   {selection.Width} × {selection.Height} px\n{Ui.PreviousRegionNextRegion}");
        actions.Visibility = Visibility.Visible;
        toolbar.MaxWidth = ActualWidth;
        double labelRoom = surface.LabelHeight(VisualTreeHelper.GetDpi(this), EditingSize ? null : selectionHint)
            + CaptureChromeLayout.Gap;
        toolbar.MaxHeight = Math.Max(0, ActualHeight - labelRoom);
        if (!EditingSize) LayoutCaptureBar();
        toolbar.Measure(RenderSize);
        PositionToolbar(toolbar.DesiredSize);
        Activate();
        if (!EditingSize)
            DefaultTarget.Focus();
        RefreshGuidance();
    }

    private void PositionToolbar(Size measured)
    {
        if (region.IsEmpty) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        DipRect selection = CaptureChromeLayout.Project(Display, region, dpi.DpiScaleX, dpi.DpiScaleY);
        if (selection.IsEmpty) return;

        toolbarBounds = inlineEditor != null && toolbarPosition is { } manual
            ? new DipRect(Math.Clamp(manual.X, 0, Math.Max(0, ActualWidth - measured.Width)),
                Math.Clamp(manual.Y, 0, Math.Max(0, ActualHeight - measured.Height)), measured.Width, measured.Height)
            : CaptureChromeLayout.Toolbar(Viewport, selection, new DipRect(0, 0, measured.Width, measured.Height), AlignLeft);
        Canvas.SetLeft(toolbar, toolbarBounds.X);
        Canvas.SetTop(toolbar, toolbarBounds.Y);
        if (actions.IsVisible) surface.ReserveToolbar(toolbarBounds);
        PositionNote();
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
        if (CaptureMenuOpen) return;
        if (inlineEditor != null)
        {
            inlineEditor.InlineKey(e, commandKeys);
            return;
        }
        if (EditingSize && e.Key is Key.ImeProcessed or Key.DeadCharProcessed) return;
        bool repeat = commandKeys.IsRepeat(e);
        // The editable preset owns typing. Track a held command across dismissal without consuming it.
        if (EditingSize && fields.PresetOwns(e.Key)) return;
        var key = ShortcutKeys.EventKey(e);
        var modifiers = Keyboard.Modifiers;
        if ((repeat || modifiers != ModifierKeys.None) && key is Key.Enter or Key.Space ||
            e.IsRepeat && (key == Key.G || EditingSize && key == Key.Escape))
        {
            e.Handled = true;
            return;
        }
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
            CaptureEscape(e.IsRepeat);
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
        if (action.HasValue && (key != Key.Enter || Keyboard.FocusedElement == DefaultTarget))
        {
            e.Handled = true;
            if (!repeat)
                Confirmed?.Invoke(action.Value);
        }
    }
}
