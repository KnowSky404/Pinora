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
    private readonly System.Windows.Shapes.Rectangle frame = new();
    private readonly ScrollViewer viewport = new();
    private readonly CommandKeyState commandKeys = new();
    private BitmapSource original;
    private readonly CancellationTokenSource lifetime = new();
    private PinAppearance appearance;
    private bool busy;
    private double zoom;
    private readonly int thumbnailSize;
    private readonly int borderWidth;
    public int Group { get; private set; } = 1;
    private PinPlayback? playback;
    public long Pixels { get; private set; }

    public PinWindow(BitmapSource bitmap, PinWindows manager, Animation? animation, long pixels,
        string? text = null, PixelColor? color = null, int number = 1)
    {
        this.manager = manager;
        commandKeys.Attach(this);
        IsVisibleChanged += (_, _) =>
        {
            if (editing == null) return;
            if (IsVisible) editing.Show();
            else editing.Hide();
        };
        Number = number;
        original = bitmap;
        Snapshot = () => new ImportedImage(original, playback == null ? null : animation, Text: text, Color: color);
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
                    Hint(Ui.PinoraDropOneImageFile);
            }
            catch (Exception) { Hint(Ui.PinoraFileUnavailable); }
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
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(5),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        ShowInTaskbar = ShowActivated = false;
        Topmost = manager.Preferences.PinTopmost;
        snap = manager.Preferences.PinSnap;
        Width = 280;
        Height = 180;
        MinWidth = MinHeight = 16;
        // A tiny non-zero alpha keeps a fully transparent pin reachable for dragging and right-click.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        var settings = manager.Preferences;
        thumbnailSize = settings.PinThumbnailSize;
        borderWidth = settings.PinBorderWidth;
        frame.Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.PinBorderColor));
        frame.IsHitTestVisible = false;
        frame.SnapsToDevicePixels = true;
        frame.HorizontalAlignment = selectionRing.HorizontalAlignment = HorizontalAlignment.Left;
        frame.VerticalAlignment = selectionRing.VerticalAlignment = VerticalAlignment.Top;
        image.SizeChanged += (_, _) => AlignFrame();
        viewport.ScrollChanged += (_, _) => AlignFrame();
        Loaded += (_, _) => AlignFrame();
        if (settings.PinBorderDashed) frame.StrokeDashArray = new DoubleCollection { 4, 2 };
        var body = new Grid
        {
            Children = { viewport, feedback, new Canvas { IsHitTestVisible = false, Children = { probe } } }
        };
        Content = new Grid { Children = { body, frame, selectionRing } };
        viewport.Content = image;
        viewport.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        viewport.VerticalContentAlignment = VerticalAlignment.Stretch;
        viewport.Focusable = false;
        SetZoom(manager.Preferences.PinActualSize ? 1 : 0);
        if (manager.Preferences.PinLocked)
            ToggleLock(false);
        viewport.PreviewMouseDoubleClick += (_, e) =>
        {
            if (editing != null || Keyboard.Modifiers != ModifierKeys.None ||
                e.ChangedButton != MouseButton.Left || e.OriginalSource != image) return;
            e.Handled = true;
            Close();
        };
        image.MouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control) Selected = !Selected;
            else if (!PositionLocked && e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (editing != null) return;
            Wheel(e.Delta, Keyboard.Modifiers, e.GetPosition(viewport));
            e.Handled = true;
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (lifetime.IsCancellationRequested) return;
            SetZoom(zoom);
            AlignFrame();
        });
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

        var menu = new ContextMenu
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 14, Padding = new Thickness(4), UseLayoutRounding = true
        };
        commandKeys.Attach(menu);
        menu.SetResourceReference(BackgroundProperty, "Surface");
        menu.SetResourceReference(ForegroundProperty, "Ink");
        menu.SetResourceReference(BorderBrushProperty, "Outline");
        ItemCollection items = menu.Items;
        MenuItem Section(string label)
        {
            var section = new MenuItem { Header = label };
            menu.Items.Add(section);
            items = section.Items;
            return section;
        }
        MenuItem Item(string name, Action action, string? thumbnailName = null)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => action();
            if (thumbnailName != null)
                ThumbnailChanged += thumbnail => item.Header = thumbnail ? thumbnailName : name;
            items.Add(item);
            return item;
        }
        void CopyText(string value)
        {
            try { manager.CopyText(value); }
            catch (ExternalException) { Hint(Ui.PinoraClipboardUnavailable); }
        }
        Item(Ui.Chinese ? "原位标注 (E)" : "Annotate in place (E)", EditPin,
            Ui.Chinese ? "恢复完整贴图并标注 (E)" : "Restore full pin and annotate (E)");
        Item(Ui.CopyDisplayedPixelsCtrlC, () => Copy(false),
            Ui.Chinese ? "复制可见区域 · Ctrl+C" : "Copy visible region · Ctrl+C");
        Item(Ui.SaveDialog + " · Ctrl+S", () => Send(CaptureAction.Save),
            Ui.Chinese ? "另存可见区域… · Ctrl+S" : "Save visible region as… · Ctrl+S");
        Item(Ui.QuickSaveToConfiguredFolder + " · Ctrl+Shift+S", () => Send(CaptureAction.QuickSave),
            Ui.Chinese ? "快速保存可见区域 · Ctrl+Shift+S" : "Quick save visible region · Ctrl+Shift+S");
        Item(Ui.Chinese ? "文字识别" : "Read text", () => Send(CaptureAction.Ocr),
            Ui.Chinese ? "识别可见区域文字" : "Read text in visible region");
        Item(Ui.Scan, () => Send(CaptureAction.Scan),
            Ui.Chinese ? "在可见区域扫码" : "Scan visible region");
        menu.Items.Add(new Separator());
        Section(Ui.Chinese ? "图像与缩放" : "Image and zoom");
        var imageItems = items;
        if (text != null)
        {
            // The source remains available after closing and reopening a flattened pin.
            // Keep this warning independent of the current editor's annotation layer.
            string label = Ui.CopySourceText + (Ui.Chinese ? "（含被遮盖的文字）" : " (includes covered text)");
            var copySource = Item(label, () => CopyText(text));
            CommandIcon.DescribeAction(copySource, label, Ui.Chinese
                ? "会复制全部原文，包括图片中被遮盖的文字和缩略区域外的文字。按 Ctrl+C 只复制当前图像。"
                : "Copies all source text, including text under redactions or outside the thumbnail. Ctrl+C copies only the displayed image.");
            System.Windows.Automation.AutomationProperties.SetAutomationId(copySource, "PinCopySourceText");
        }
        if (color.HasValue)
        {
            Item(Ui.EditColorDialog, () =>
            {
                if (!busy)
                    TextPin.EditCard(this, color.Value, annotation?.HasMarks == true || !TextPin.IsSolidCard(original, color.Value), updated =>
                    {
                        RestoreFull();
                        annotation = null;
                        original = updated.Image;
                        image.Source = original;
                        text = updated.Text!;
                        color = updated.Color;
                        appearance = default;
                        SetZoom(zoom);
                    });
            });
            foreach (var format in Enum.GetValues<SampleFormat>())
                Item(Ui.CopyLabel + format, () => CopyText(color!.Value.Format(format)));
        }
        Item(Ui.CropThumbnailOrExactSizeDialog, () => Region(manager));
        var restore = Item(Ui.RestoreFullPin, RestoreFull);
        var saveFull = Item(Ui.Chinese ? "另存完整贴图…" : "Save full pin as…", SaveFullPin);
        restore.Visibility = saveFull.Visibility = Visibility.Collapsed;
        ThumbnailChanged += thumbnail => restore.Visibility = saveFull.Visibility =
            thumbnail ? Visibility.Visible : Visibility.Collapsed;
        Item(Ui.MagnifierM, ToggleLoupe);
        Section(Ui.Chinese ? "窗口与贴靠" : "Window and snapping");
        Item(Ui.SnapToEdgesOnOff, () => { snap = !snap; UpdateTitle(); });
        position.Click += (_, _) => ToggleLock();
        items.Add(position);
        Item(Ui.ClickThroughRecoverFromTray, EnableThrough);
        Item(Ui.AlwaysOnTopOnOff, () => Topmost = !Topmost);
        var gif = new MenuItem { Header = "GIF" };
        if (animation != null)
        {
            menu.Items.Add(gif);
            items = gif.Items;
            Item(Ui.Chinese ? "固定当前帧" : "Freeze current frame", () =>
            {
                if (busy) return;
                FreezeFrame();
                animation = null;
                menu.Items.Remove(gif);
                gif.Items.Clear();
            });
            Item(Ui.CopyOriginalGIFIncludesMetadata, () => Run(token => CaptureOutput.CopyGif(original, animation.Original, token)));
            Item(Ui.PlayPauseSpace, playback!.Toggle);
            Item(Ui.Chinese ? "上一帧 (1)" : "Previous frame (1)", () => playback.Step(-1));
            Item(Ui.Chinese ? "下一帧 (2)" : "Next frame (2)", () => playback.Step(1));
            Item(Ui.HalfSpeed, () => { playback.Speed(.5); UpdateTitle(); });
            Item(Ui.NormalSpeed, () => { playback.Speed(1); UpdateTitle(); });
            Item(Ui.DoubleSpeed, () => { playback.Speed(2); UpdateTitle(); });
        }
        items = imageItems;
        if (animation == null) Item(Ui.CopyOriginal, () => Copy(true),
            Ui.Chinese ? "复制完整原图" : "Copy full original");
        Item(Ui.FitWindow, () => SetZoom(0));
        Item(playback == null ? Ui.ActualPixels : (Ui.Chinese ? "实际像素" : "Actual pixels"), () => SetZoom(1));
        var transforms = Section(Ui.Chinese ? "旋转与滤镜" : "Rotation and filters");
        var transformLabel = transforms.Header;
        ThumbnailChanged += thumbnail => transforms.Header = thumbnail
            ? (Ui.Chinese ? "旋转与滤镜（恢复完整贴图）" : "Rotation and filters (restores full pin)") : transformLabel;
        menu.Opened += (_, _) => transforms.IsEnabled = playback == null;
        {
            Item(Ui.RotateRightR, () => Change(PinChange.Clockwise));
            Item(Ui.RotateLeftShiftR, () => Change(PinChange.Counterclockwise));
            Item(Ui.FlipHorizontallyH, () => Change(PinChange.Horizontal));
            Item(Ui.FlipVerticallyV, () => Change(PinChange.Vertical));
            Item(Ui.ResetOrientation, () => Change(PinChange.ResetOrientation));
            Item(Ui.Grayscale, () => Change(PinChange.Grayscale));
            Item(Ui.Invert, () => Change(PinChange.Invert));
        }
        Section(Ui.Chinese ? "透明度与背景" : "Opacity and background");
        Item(Ui.OpacityCtrlWheel, () => SetOpacity(Opacity == 1 ? 50 : 100));
        Item(Ui.LightDarkBackground, () => Background = Background == Brushes.Black ? Brushes.White : Brushes.Black);
        GroupMenu(menu, manager);
        items = menu.Items;
        Item(Ui.HidePin, Hide);
        Item(Ui.ClosePinEsc, Close);
        ContextMenu = menu;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var key = ShortcutKeys.EventKey(e);
        if (editing != null) { editing.PinKey(sender, e); return; }
        bool repeat = commandKeys.IsRepeat(e);
        var modifiers = Keyboard.Modifiers;
        if (modifiers != ModifierKeys.None &&
            !(modifiers == ModifierKeys.Control && key is Key.C or Key.S) &&
            !(modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.S) &&
            !(modifiers == ModifierKeys.Shift && key is Key.R or Key.OemPlus)) return;
        if (repeat && key is Key.S or Key.C or Key.M or Key.E or Key.Escape or Key.F3) return;
        if (key == Key.S && Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))
            Send(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? CaptureAction.QuickSave : CaptureAction.Save);
        else if (key == Key.E && Keyboard.Modifiers == ModifierKeys.None)
            EditPin();
        else if (key == Key.L && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat)
                ToggleLock();
        }
        else if (key == Key.M)
            ToggleLoupe();
        else if (key == Key.F2 && probing)
            Probe(manager.CopyText);
        else if (key == Key.F3 && probing)
        {
            format = (SampleFormat)(((int)format + 1) % Enum.GetValues<SampleFormat>().Length);
            Probe();
        }
        else if (key == Key.Escape && probing)
            ToggleLoupe();
        else if (key == Key.Escape)
            Close();
        else if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.C)
            Copy(false);
        else if (playback != null && !busy && Keyboard.Modifiers == ModifierKeys.None &&
                 key is Key.D1 or Key.D2 or Key.NumPad1 or Key.NumPad2)
            playback.Step(key is Key.D1 or Key.NumPad1 ? -1 : 1);
        else if (playback != null && !busy &&
                 (Keyboard.Modifiers == ModifierKeys.None && key is Key.Add or Key.Subtract or Key.OemMinus ||
                  Keyboard.Modifiers == ModifierKeys.Shift && key == Key.OemPlus))
        {
            playback.ChangeRate(key is Key.OemMinus or Key.Subtract ? -1 : 1);
            UpdateTitle();
        }
        else if (key == Key.Space && playback != null)
        {
            if (!e.IsRepeat)
                playback.Toggle();
        }
        else if (key == Key.R)
            Change(Keyboard.Modifiers == ModifierKeys.Shift ? PinChange.Counterclockwise : PinChange.Clockwise);
        else if (key == Key.H)
            Change(PinChange.Horizontal);
        else if (key == Key.V)
            Change(PinChange.Vertical);
        else if (key == Key.D5)
            Change(PinChange.Grayscale);
        else if (key == Key.D6)
            Change(PinChange.Invert);
        else if (key == Key.D1)
            SetZoom(1);
        else if (key == Key.D0)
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
        AlignFrame();
        UpdateTitle();
    }

    private void Copy(bool raw) => Run(token => manager.CopyImage(raw ? original : DisplayedPixels, token));

    private void Change(PinChange change)
    {
        if (playback != null || busy) return;
        var next = appearance.Apply(change);
        if (next == appearance) return;
        RestoreFull();
        Run(token => Render(next, token));
    }

    private async Task Render(PinAppearance next, CancellationToken token)
    {
        var rendered = next == default ? original :
            await Task.Run(() => Transform(original, next, token), token);
        token.ThrowIfCancellationRequested();
        image.Source = rendered;
        annotation = null;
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
                Hint(Ui.PinoraOperationFailedRetry);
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
        var pixels = new byte[CapturedFrame.ByteCount(new(0, 0, width, height))];
        int stride = width * 4;
        int rows = Math.Min(height, Math.Max(1, 1024 * 1024 / stride));
        var band = new byte[rows * stride];
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        for (int y = 0; y < height; y += rows)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(rows, height - y);
            bgra.CopyPixels(new Int32Rect(0, y, width, count), band, stride, 0);
            appearance.TransformRows(band.AsSpan(0, count * stride), width, height, y, pixels, token);
        }
        token.ThrowIfCancellationRequested();
        var (w, h) = appearance.Size(width, height);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        result.Freeze();
        return result;
    }
}
