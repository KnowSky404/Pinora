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
    public int Group { get; private set; } = 1;
    private readonly PinPlayback? playback;
    public long Pixels { get; }

    public PinWindow(BitmapSource bitmap, PinWindows manager, Animation? animation, long pixels,
        string? text = null, PixelColor? color = null)
    {
        original = bitmap;
        Snapshot = () => new ImportedImage(original, animation, Text: text, Color: color);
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
        Topmost = true;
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
        DockPanel.SetDock(bar, Dock.Top);
        Content = new Border { BorderThickness = new Thickness(1), BorderBrush = SystemColors.ActiveBorderBrush,
            Child = new DockPanel { Children = { bar, new Grid
            {
                Children = { viewport, new Canvas { IsHitTestVisible = false, Children = { probe } } }
            } } } };
        viewport.Content = image;
        viewport.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        viewport.VerticalContentAlignment = VerticalAlignment.Stretch;
        viewport.Focusable = false;
        SetZoom(0);
        image.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                SetZoom(zoom == 0 ? 1 : 0);
            else if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
                Opacity = Math.Clamp(Opacity + Math.Sign(e.Delta) * .1, .2, 1);
            else
                SetZoom(Math.Clamp(CurrentScale() * (e.Delta > 0 ? 1.2 : 1 / 1.2), .05, 8));
            e.Handled = true;
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => SetZoom(zoom));
        PreviewKeyDown += HandleKey;
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };

        var menu = new ContextMenu { Padding = new Thickness(5) };
        menu.SetResourceReference(ItemsControl.ItemsPanelProperty, "PinGrid");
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
        Item("\uE7C9", Ui.SnapToEdgesOnOff, () => { snap = !snap; UpdateTitle(); });
        Item("\uE962", Ui.ClickThroughRecoverFromTray, EnableThrough);
        Item("\uE718", Ui.AlwaysOnTopOnOff, () => Topmost = !Topmost);
        Item("\uE8B9", Ui.CopyDisplayedPixelsCtrlC, () => Copy(false));
        if (animation != null)
        {
            Item("\uE8B2", Ui.CopyOriginalGIFIncludesMetadata, () => Run(token => CaptureOutput.CopyGif(original, animation.Original, token)));
            Item("\uE768", Ui.PlayPauseSpace, playback!.Toggle);
            Item("\uE892", Ui.Chinese ? "上一帧 (1)" : "Previous frame (1)", () => playback.Step(-1));
            Item("\uE893", Ui.Chinese ? "下一帧 (2)" : "Next frame (2)", () => playback.Step(1));
            Item("\uE738", Ui.HalfSpeed, () => { playback.Speed(.5); UpdateTitle(); });
            Item("\uE916", Ui.NormalSpeed, () => { playback.Speed(1); UpdateTitle(); });
            Item("\uE710", Ui.DoubleSpeed, () => { playback.Speed(2); UpdateTitle(); });
        }
        else
            Item("\uE8A5", Ui.CopyOriginal, () => Copy(true));
        Item("\uE9A6", Ui.FitWindow, () => SetZoom(0));
        Item("\uE9A8", playback == null ? Ui.ActualPixels : (Ui.Chinese ? "实际像素" : "Actual pixels"), () => SetZoom(1));
        if (animation == null)
        {
            Item("\uE7AD", Ui.RotateRightR, () => Change(PinChange.Clockwise));
            Item("\uE7A7", Ui.RotateLeftShiftR, () => Change(PinChange.Counterclockwise));
            Item("\uE8AB", Ui.FlipHorizontallyH, () => Change(PinChange.Horizontal));
            Item("\uE8AA", Ui.FlipVerticallyV, () => Change(PinChange.Vertical));
            Item("\uE72C", Ui.ResetOrientation, () => Change(PinChange.ResetOrientation));
            Item("\uE7F4", Ui.Grayscale, () => Change(PinChange.Grayscale));
            Item("\uE793", Ui.Invert, () => Change(PinChange.Invert));
        }
        Item("\uE790", Ui.OpacityCtrlWheel, () => Opacity = Opacity == 1 ? .5 : 1);
        Item("\uE706", Ui.LightDarkBackground, () => Background = Background == Brushes.Black ? Brushes.White : Brushes.Black);
        foreach (int group in new[] { 1, 2, 3 })
            Item(group switch { 1 => "①", 2 => "②", _ => "③" },
                (Ui.Chinese ? $"移至分组 {group}" : $"Move to group {group}"), () => { Group = group; UpdateTitle(); });
        Item("\uE890", Ui.ShowOnlyThisGroup, () => manager.Isolate(Group));
        Item("\uE902", Ui.ShowAllGroups, manager.ShowAll);
        Item("\uED1A", Ui.HidePin, Hide);
        Item("\uE711", Ui.ClosePinEsc, Close);
        ContextMenu = menu;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.M)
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

    private void UpdateTitle() => Title = $"Pinora · {Group} · " + (zoom == 0 ? Ui.Fit : $"{zoom:P0}") +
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
