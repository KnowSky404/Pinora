using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindow : Window
{
    private readonly Image image = new() { Stretch = Stretch.Uniform, Cursor = Cursors.SizeAll };
    private readonly ScrollViewer viewport = new();
    private BitmapSource original;
    private readonly CancellationTokenSource lifetime = new();
    private PinAppearance appearance;
    private bool busy;
    private double zoom;
    private readonly int thumbnailSize;
    private readonly int borderWidth;
    public int Group { get; private set; } = 1;
    private readonly PinPlayback? playback;
    public long Pixels { get; }

    public PinWindow(BitmapSource bitmap, PinWindows manager, Animation? animation, long pixels,
        string? text = null, PixelColor? color = null, int number = 1)
    {
        Number = number;
        original = bitmap;
        Snapshot = () => new ImportedImage(original, animation, Text: text, Color: color);
        feedback.SetResourceReference(TextBlock.BackgroundProperty, "Surface");
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        probe = new PixelLoupe(manager.Preferences.Loupe);
        SetupControls(manager);
        Pixels = pixels;
        AllowDrop = true;
        PreviewDragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop, false) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (e.Data.GetData(DataFormats.FileDrop, false) is string[] { Length: 1 } files)
                    manager.Dropped?.Invoke(files[0]);
                else
                    Title = Ui.PinoraDropOneImageFile;
            }
            catch (Exception) { Title = Ui.PinoraFileUnavailable; }
        };
        if (animation != null)
        {
            playback = new PinPlayback(animation, image);
            playback.Attach(this);
        }
        image.Source = original;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 24, ResizeBorderThickness = new Thickness(5),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        ShowInTaskbar = ShowActivated = false;
        Topmost = manager.Preferences.PinTopmost;
        snap = manager.Preferences.PinSnap;
        Background = SystemColors.WindowBrush;
        Width = 280;
        Height = 180;
        MinWidth = 100;
        MinHeight = 72;
        var close = new Button { Content = "×", Width = 32, Padding = new Thickness(0), ToolTip = Ui.ClosePin, Margin = new Thickness(0, 2, 4, 2) };
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => Close();
        System.Windows.Automation.AutomationProperties.SetName(close, Ui.ClosePin);
        DockPanel.SetDock(close, Dock.Right);
        var caption = new TextBlock { Margin = new Thickness(7, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(32, 56, 47)) };
        caption.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Title)) { Source = this });
        var bar = new DockPanel { Height = 28, Background = new SolidColorBrush(Color.FromRgb(237, 242, 239)), Children = { close, caption } };
        bar.SetResourceReference(Panel.BackgroundProperty, "Sidebar");
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        SetResourceReference(BackgroundProperty, "Surface");
        DockPanel.SetDock(bar, Dock.Top);
        var settings = manager.Preferences;
        thumbnailSize = settings.PinThumbnailSize;
        borderWidth = settings.PinBorderWidth;
        var frame = new System.Windows.Shapes.Rectangle
        {
            Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.PinBorderColor)),
            StrokeThickness = borderWidth,
            IsHitTestVisible = false
        };
        if (settings.PinBorderDashed) frame.StrokeDashArray = new DoubleCollection { 4, 2 };
        var body = new DockPanel { Margin = new Thickness(borderWidth), Children = { bar, new Grid
            {
                Children = { viewport, feedback, new Canvas { IsHitTestVisible = false, Children = { probe } } }
        } } };
        Content = new Grid { Children = { body, frame } };
        viewport.Content = image;
        viewport.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        viewport.VerticalContentAlignment = VerticalAlignment.Stretch;
        viewport.Focusable = false;
        SetZoom(manager.Preferences.PinActualSize ? 1 : 0);
        if (manager.Preferences.PinLocked)
            ToggleLock(false);
        image.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                SetZoom(zoom == 0 ? 1 : 0);
            else if (!PositionLocked && e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        };
        PreviewMouseWheel += (_, e) =>
        {
            Wheel(e.Delta, Keyboard.Modifiers, e.GetPosition(viewport));
            e.Handled = true;
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => SetZoom(zoom));
        hideFeedback.Tick += (_, _) =>
        {
            hideFeedback.Stop();
            feedback.Visibility = Visibility.Collapsed;
        };
        PreviewKeyDown += HandleKey;
        Closed += (_, _) =>
        {
            hideFeedback.Stop();
            lifetime.Cancel();
            lifetime.Dispose();
        };

        var menu = new ContextMenu();
        menu.SetResourceReference(TemplateProperty, "PinGrid");
        void Item(string glyph, string name, Action action)
        {
            var item = CommandIcon.Menu(glyph, name);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        void CopyText(string value)
        {
            try { Clipboard.SetText(value); }
            catch (ExternalException) { Title = Ui.PinoraClipboardUnavailable; }
        }
        if (text != null)
            Item("\uE8C8", Ui.CopySourceText, () => CopyText(text));
        if (color.HasValue)
        {
            Item("\uE790", Ui.EditColorDialog, () =>
            {
                if (!busy)
                    TextPin.EditCard(this, color.Value, updated =>
                    {
                        RestoreFull();
                        original = updated.Image;
                        image.Source = original;
                        text = updated.Text!;
                        color = updated.Color;
                        appearance = default;
                        SetZoom(zoom);
                    });
            });
            foreach (var format in Enum.GetValues<SampleFormat>())
                Item(format switch
                {
                    SampleFormat.Hex => "\uE943", SampleFormat.LowerHex => "\uE944",
                    SampleFormat.Rgb => "\uE2B1", SampleFormat.Hsl => "\uE81E",
                    SampleFormat.Hsv => "\uE809", _ => "\uE9E6"
                }, Ui.CopyLabel + format, () => CopyText(color!.Value.Format(format)));
        }
        Item("\uE7A8", Ui.CropThumbnailOrExactSizeDialog, () => Region(manager));
        Item("\uE923", Ui.RestoreFullPin, RestoreFull);
        Item("\uE721", Ui.MagnifierM, ToggleLoupe);
        Item("M2,2 V18 M18,2 V18 M5,6 H15 V14 H5 Z", Ui.SnapToEdgesOnOff, () => { snap = !snap; UpdateTitle(); });
        position.Click += (_, _) => ToggleLock();
        menu.Items.Add(position);
        Item("\uE962", Ui.ClickThroughRecoverFromTray, EnableThrough);
        Item("\uE718", Ui.AlwaysOnTopOnOff, () => Topmost = !Topmost);
        Item("\uE8B9", Ui.CopyDisplayedPixelsCtrlC, () => Copy(false));
        if (animation != null)
        {
            Item("\uE8B2", Ui.CopyOriginalGIFIncludesMetadata, () => Run(token => CaptureOutput.CopyGif(original, animation.Original, token)));
            Item("\uE768", Ui.PlayPauseSpace, playback!.Toggle);
            Item("\uE892", Ui.Chinese ? "上一帧 (1)" : "Previous frame (1)", () => playback.Step(-1));
            Item("\uE893", Ui.Chinese ? "下一帧 (2)" : "Next frame (2)", () => playback.Step(1));
            Item("M10,4 L3,10 L10,16 Z M17,4 L10,10 L17,16 Z", Ui.HalfSpeed, () => { playback.Speed(.5); UpdateTitle(); });
            Item("M2,15 A8,8 0 1 1 18,15 Z M10,12 L14,7", Ui.NormalSpeed, () => { playback.Speed(1); UpdateTitle(); });
            Item("M3,4 L10,10 L3,16 Z M10,4 L17,10 L10,16 Z", Ui.DoubleSpeed, () => { playback.Speed(2); UpdateTitle(); });
        }
        else
            Item("M6,6 H17 V18 H6 Z M3,14 V2 H13 M9,12 H14 M11.5,9.5 V14.5", Ui.CopyOriginal, () => Copy(true));
        Item("\uE9A6", Ui.FitWindow, () => SetZoom(0));
        Item("M2,7 V2 H7 M13,2 H18 V7 M18,13 V18 H13 M7,18 H2 V13 M8,9 L10,7 V13 M8,13 H12", playback == null ? Ui.ActualPixels : (Ui.Chinese ? "实际像素" : "Actual pixels"), () => SetZoom(1));
        if (animation == null)
        {
            Item("M17,9 A7,7 0 1 0 15,15 M12,9 H17 V4", Ui.RotateRightR, () => Change(PinChange.Clockwise));
            Item("M3,9 A7,7 0 1 1 5,15 M8,9 H3 V4", Ui.RotateLeftShiftR, () => Change(PinChange.Counterclockwise));
            Item("M10,1 V19 M7,4 L2,16 H7 Z M13,4 L18,16 H13 Z", Ui.FlipHorizontallyH, () => Change(PinChange.Horizontal));
            Item("M1,10 H19 M4,7 L16,2 V7 Z M4,13 L16,18 V13 Z", Ui.FlipVerticallyV, () => Change(PinChange.Vertical));
            Item("\uE72C", Ui.ResetOrientation, () => Change(PinChange.ResetOrientation));
            Item("M2,4 H18 V16 H2 Z M6,4 V16 M10,4 V16 M12,4 V16 M14,4 V16 M16,4 V16", Ui.Grayscale, () => Change(PinChange.Grayscale));
            Item("M10,2 A8,8 0 1 1 10,18 A8,8 0 1 1 10,2 M10,2 V18 M12,3 V17 M14,4 V16 M16,6 V14", Ui.Invert, () => Change(PinChange.Invert));
        }
        Item("M10,2 C7,6 4,9 4,12 A6,6 0 0 0 16,12 C16,9 13,6 10,2 Z M10,3 V18", Ui.OpacityCtrlWheel, () => SetOpacity(Opacity == 1 ? 50 : 100));
        Item("\uE706", Ui.LightDarkBackground, () => Background = Background == Brushes.Black ? Brushes.White : Brushes.Black);
        foreach (int group in new[] { 1, 2, 3 })
            Item(group switch { 1 => "①", 2 => "②", _ => "③" },
                (Ui.Chinese ? $"移至分组 {group}" : $"Move to group {group}"), () => { Group = group; UpdateTitle(); });
        Item("M2,10 Q10,-1 18,10 Q10,21 2,10 Z M7,10 A3,3 0 1 1 13,10 A3,3 0 1 1 7,10", Ui.ShowOnlyThisGroup, () => manager.Isolate(Group));
        Item("M2,3 H8 V9 H2 Z M12,3 H18 V9 H12 Z M7,12 H13 V18 H7 Z", Ui.ShowAllGroups, manager.ShowAll);
        Item("\uED1A", Ui.HidePin, Hide);
        Item("\uE711", Ui.ClosePinEsc, Close);
        ContextMenu = menu;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat)
                ToggleLock();
        }
        else if (e.Key == Key.M)
            ToggleLoupe();
        else if (e.Key == Key.F2 && probing)
            probe.Copy();
        else if (e.Key == Key.F3 && probing)
        {
            format = (SampleFormat)(((int)format + 1) % Enum.GetValues<SampleFormat>().Length);
            Probe();
        }
        else if (e.Key == Key.Escape && probing)
            ToggleLoupe();
        else if (e.Key == Key.Escape)
            Close();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
            Copy(false);
        else if (playback != null && !busy && Keyboard.Modifiers == ModifierKeys.None &&
                 e.Key is Key.D1 or Key.D2 or Key.NumPad1 or Key.NumPad2)
            playback.Step(e.Key is Key.D1 or Key.NumPad1 ? -1 : 1);
        else if (playback != null && !busy &&
                 (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Add or Key.Subtract or Key.OemMinus ||
                  Keyboard.Modifiers == ModifierKeys.Shift && e.Key == Key.OemPlus))
        {
            playback.ChangeRate(e.Key is Key.OemMinus or Key.Subtract ? -1 : 1);
            UpdateTitle();
        }
        else if (e.Key == Key.Space && playback != null)
        {
            if (!e.IsRepeat)
                playback.Toggle();
        }
        else if (e.Key == Key.R)
            Change(Keyboard.Modifiers == ModifierKeys.Shift ? PinChange.Counterclockwise : PinChange.Clockwise);
        else if (e.Key == Key.H)
            Change(PinChange.Horizontal);
        else if (e.Key == Key.V)
            Change(PinChange.Vertical);
        else if (e.Key == Key.D5)
            Change(PinChange.Grayscale);
        else if (e.Key == Key.D6)
            Change(PinChange.Invert);
        else if (e.Key == Key.D1)
            SetZoom(1);
        else if (e.Key == Key.D0)
            SetZoom(0);
        else
            return;
        e.Handled = true;
    }

    private void UpdateTitle() => Title = $"#{Number} · " + (PositionLocked ? Ui.Locked + " · " : "") +
        $"Pinora · {Group} · " + (zoom == 0 ? Ui.Fit : $"{zoom:P0}") +
        (playback == null ? "" : $" · {playback.Rate:0.##}×") + (snap ? Ui.Snap : "") + (full != null ? Ui.ThumbnailLabel : "") + (appearance.Gray ? Ui.Gray : "") + (appearance.Inverted ? Ui.InvertLabel : "");

    private double CurrentScale()
    {
        if (zoom != 0)
            return zoom;
        var source = (BitmapSource)image.Source;
        var dpi = VisualTreeHelper.GetDpi(this);
        return Math.Min(viewport.ActualWidth * dpi.DpiScaleX / source.PixelWidth,
            viewport.ActualHeight * dpi.DpiScaleY / source.PixelHeight);
    }

    private void SetZoom(double scale)
    {
        zoom = scale;
        image.MaxWidth = image.MaxHeight = full != null && scale == 0 ? thumbnailSize : double.PositiveInfinity;
        var source = (BitmapSource)image.Source;
        var dpi = VisualTreeHelper.GetDpi(this);
        viewport.HorizontalScrollBarVisibility = viewport.VerticalScrollBarVisibility =
            scale == 0 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        image.Width = scale == 0 ? double.NaN : source.PixelWidth * scale / dpi.DpiScaleX;
        image.Height = scale == 0 ? double.NaN : source.PixelHeight * scale / dpi.DpiScaleY;
        UpdateTitle();
    }

    private void Copy(bool raw) => Run(token => CaptureOutput.Copy(raw ? original : (BitmapSource)image.Source, token));

    private void Change(PinChange change)
    {
        if (playback == null && !busy)
        {
            RestoreFull();
            Run(token => Render(change, token));
        }
    }

    private async Task Render(PinChange change, CancellationToken token)
    {
        var next = appearance.Apply(change);
        var rendered = next == default ? original :
            await Task.Run(() => Transform(original, next, token), token);
        token.ThrowIfCancellationRequested();
        image.Source = rendered;
        appearance = next;
        SetZoom(zoom);
    }

    private async void Run(Func<CancellationToken, Task> action)
    {
        if (busy || lifetime.IsCancellationRequested)
            return;
        busy = true;
        Title = Ui.PinoraWorkingDialog;
        try
        {
            await action(lifetime.Token);
            if (!lifetime.IsCancellationRequested)
                UpdateTitle();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is ExternalException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException
            or NotSupportedException or System.IO.IOException)
        {
            if (!lifetime.IsCancellationRequested)
                Title = Ui.PinoraOperationFailedRetry;
        }
        finally
        {
            busy = false;
        }
    }

    internal static BitmapSource Transform(BitmapSource source, PinAppearance appearance, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int width = source.PixelWidth, height = source.PixelHeight;
        var bytes = new byte[CapturedFrame.ByteCount(new(0, 0, width, height))];
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        bgra.CopyPixels(bytes, width * 4, 0);
        var pixels = appearance.TransformBgra(bytes, width, height, token);
        var (w, h) = appearance.Size(width, height);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        result.Freeze();
        return result;
    }
}
