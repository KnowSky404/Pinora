using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class AnnotationSurface(AnnotationLayer layer) : FrameworkElement
{
    public DrawingGroup? Preview { get; set; }

    protected override void OnRender(DrawingContext drawingContext)
    {
        layer.Draw(drawingContext);
        if (Preview != null)
            drawingContext.DrawDrawing(Preview);
    }
}

public partial class EditorWindow : Window
{
    private readonly AnnotationSurface surface;
    private CancellationTokenSource? pendingEffect;
    private readonly List<Point> points = [];
    private static readonly Brush[] Palette =
        [Brushes.Crimson, Brushes.Gold, Brushes.DodgerBlue, Brushes.LimeGreen, Brushes.White, Brushes.Black];

    internal AnnotationLayer Layer { get; }
    private readonly Func<CaptureAction, BitmapSource, CancellationToken, Task<bool>> output;
    private MarkTool Tool => (MarkTool)Tools.SelectedItem;

    internal EditorWindow(BitmapSource bitmap, Func<CaptureAction, BitmapSource, CancellationToken, Task<bool>> output)
    {
        this.output = output;
        InitializeComponent();
        Layer = new AnnotationLayer(bitmap);
        surface = new AnnotationSurface(Layer)
        {
            Width = bitmap.PixelWidth,
            Height = bitmap.PixelHeight,
            Cursor = Cursors.Cross
        };
        Stage.Child = surface;
        DpiChanged += (_, e) => UpdateZoom(e.NewDpi);
        surface.MouseLeftButtonDown += Begin;
        surface.MouseMove += Move;
        surface.MouseLeftButtonUp += End;
        surface.LostMouseCapture += (_, _) => ResetPreview();
        surface.MouseRightButtonDown += (_, _) => surface.ReleaseMouseCapture();
        ColorsList.ItemsSource = new[] { "Red", "Yellow", "Blue", "Green", "White", "Black" };
        ColorsList.SelectedIndex = 0;
        Pattern.ItemsSource = Enum.GetValues<LinePattern>();
        Pattern.SelectedIndex = 0;
        Angle.ItemsSource = new[] { "0°", "15°", "30°", "45°", "90°", "180°", "270°", "315°", "330°", "345°" };
        Series.ItemsSource = new[] { "1, 2…", "A1…", "B1…", "C1…" };
        Angle.SelectedIndex = Series.SelectedIndex = 0;
        Tools.ItemsSource = Enum.GetValues<MarkTool>();
        Tools.SelectedIndex = 0;
        Zoom.ItemsSource = new[] { "Fit", "50%", "100%", "200%" };
        Zoom.SelectedIndex = 0;
        RefreshHistory();
    }

    private void SelectTool(object sender, SelectionChangedEventArgs e)
    {
        bool effect = Tool is MarkTool.Blur or MarkTool.Mosaic or MarkTool.Magnify;
        EffectSize.Maximum = Tool == MarkTool.Magnify ? 8 : 128;
        EffectSize.ToolTip = Tool == MarkTool.Magnify ? "Magnification 2–8×" : "Size in pixels";
        Angle.IsEnabled = !effect && Tool is not (MarkTool.Redact or MarkTool.Eraser);
        Series.Visibility = Tool == MarkTool.Number ? Visibility.Visible : Visibility.Collapsed;
        EffectOptions.Visibility = effect ? Visibility.Visible : Visibility.Collapsed;
        Pattern.Visibility = Tool is MarkTool.Line or MarkTool.Arrow or MarkTool.Rectangle or MarkTool.Ellipse or MarkTool.Pencil
            ? Visibility.Visible : Visibility.Collapsed;
        Stroke.IsEnabled = ColorsList.IsEnabled = !effect;
        LabelText.Visibility = Tool == MarkTool.Text ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = Tool switch
        {
            MarkTool.Text => "Type above, then click the image to place text.",
            MarkTool.Eraser => "Click a mark to remove it.",
            MarkTool.Magnify => "Drag to magnify the center of the selected area.",
            MarkTool.AreaBrush => "Draw a closed area to fill it with the current color.",
            MarkTool.Number => "Click to place the next number.",
            MarkTool.Blur or MarkTool.Mosaic => "Drag to apply. For sensitive data, use solid Redact instead.",
            MarkTool.Redact => "Drag to cover pixels with solid black.",
            _ => "Drag on the image to draw. Right-click to discard the current stroke."
        };
    }

    private void ZoomChanged(object sender, SelectionChangedEventArgs e) => UpdateZoom();
    private void ViewportChanged(object sender, SizeChangedEventArgs e) => UpdateZoom();

    private void UpdateZoom() => UpdateZoom(VisualTreeHelper.GetDpi(this));

    internal void UpdateZoom(DpiScale dpi)
    {
        // Fit uses the viewport in DIPs. Explicit percentages are physical pixels per image pixel.
        double scale = Zoom.SelectedIndex switch { 1 => 0.5, 2 => 1, 3 => 2, _ => 0 };
        if (scale > 0)
        {
            surface.LayoutTransform = new ScaleTransform(scale / dpi.DpiScaleX, scale / dpi.DpiScaleY);
            return;
        }
        double fit = Math.Min(1, Math.Min(Viewport.ActualWidth / surface.Width, Viewport.ActualHeight / surface.Height));
        if (fit > 0)
            surface.LayoutTransform = new ScaleTransform(fit, fit);
    }

    private Point Position(MouseEventArgs e)
    {
        var point = e.GetPosition(surface);
        return new Point(Math.Clamp(point.X, 0, surface.Width), Math.Clamp(point.Y, 0, surface.Height));
    }

    private void Begin(object sender, MouseButtonEventArgs e)
    {
        var point = Position(e);
        if (Tool == MarkTool.Eraser)
        {
            try
            {
                Layer.Erase(point);
                Status.Text = "Click a mark to remove it.";
            }
            catch (InvalidOperationException error)
            {
                Status.Text = error.Message;
            }
            RefreshHistory();
            return;
        }
        if (Tool == MarkTool.Text && string.IsNullOrWhiteSpace(LabelText.Text))
        {
            LabelText.Focus();
            return;
        }
        if (surface.CaptureMouse())
        {
            points.Add(point);
            Preview();
        }
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (!surface.IsMouseCaptured || points.Count == 0)
            return;

        Point point = Position(e);
        if (Tool is MarkTool.Pencil or MarkTool.Highlight or MarkTool.AreaBrush)
        {
            if (points.Count >= 8192 || (point - points[^1]).Length < 1)
                return;
            points.Add(point);
        }
        else if (points.Count == 1)
            points.Add(point);
        else
            points[1] = point;

        Preview();
    }

    private void Preview()
    {
        Layer.Series = Series.SelectedIndex > 0 ? ((char)('A' + Series.SelectedIndex - 1)).ToString() : "";
        surface.Preview = Layer.Create(Tool, points, Palette[ColorsList.SelectedIndex], Stroke.Value, LabelText.Text,
            Pattern.Visibility == Visibility.Visible ? (LinePattern)Pattern.SelectedItem : LinePattern.Solid,
            EllipseMask.IsChecked == true, int.Parse(((string)Angle.SelectedItem)[..^1]));
        surface.InvalidateVisual();
    }

    private void End(object sender, MouseButtonEventArgs e)
    {
        if (!surface.IsMouseCaptured)
            return;
        try
        {
            Move(sender, e);
            if (Tool is MarkTool.Blur or MarkTool.Mosaic or MarkTool.Magnify)
            {
                var area = new Rect(points[0], points[^1]);
                surface.ReleaseMouseCapture();
                ApplyEffect(area);
            }
            else if (surface.Preview is { } mark && !mark.Bounds.IsEmpty)
                Layer.Add(Tool, mark);
        }
        catch (InvalidOperationException error)
        {
            Status.Text = error.Message;
        }
        finally
        {
            surface.ReleaseMouseCapture();
            RefreshHistory();
        }
    }

    private async void ApplyEffect(Rect area)
    {
        if (pendingEffect != null || area.Width <= 0 || area.Height <= 0)
            return;
        using var request = new CancellationTokenSource();
        pendingEffect = request;
        void Cancel(object? sender, EventArgs e) => request.Cancel();
        Closed += Cancel;
        Focus();
        Workspace.IsEnabled = false;
        Status.Text = "Applying effect… Esc to cancel.";
        try
        {
            await Layer.ApplyEffect(Tool, area, (int)EffectSize.Value, EllipseMask.IsChecked == true, request.Token);
            Status.Text = "Effect applied. For sensitive content use solid Redact.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            Status.Text = "Effect cancelled.";
        }
        catch (Exception error)
        {
            CaptureMetrics.Log.OperationFailed(error.HResult);
            Status.Text = error is InvalidOperationException ? error.Message : "Could not apply effect. Try a smaller region.";
        }
        finally
        {
            Closed -= Cancel;
            pendingEffect = null;
            Workspace.IsEnabled = true;
            RefreshHistory();
        }
    }

    private void ResetPreview()
    {
        points.Clear();
        surface.Preview = null;
        surface.InvalidateVisual();
    }

    private void RefreshHistory()
    {
        Undo.IsEnabled = Layer.CanUndo;
        Redo.IsEnabled = Layer.CanRedo;
        surface.InvalidateVisual();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (pendingEffect != null)
        {
            if (e.Key == Key.Escape)
                pendingEffect.Cancel();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (surface.IsMouseCaptured)
                surface.ReleaseMouseCapture();
            else
                Close();
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox || surface.IsMouseCaptured)
            return;

        switch (e.Key)
        {
            case Key.Z: Layer.Undo(); break;
            case Key.Y: Layer.Redo(); break;
            case Key.C: Finish(CaptureAction.Copy); break;
            case Key.S: Finish(CaptureAction.Save); break;
            default: return;
        }
        e.Handled = true;
        RefreshHistory();
    }

    private OutputStyle? ReadStyle()
    {
        if (!int.TryParse(Radius.Text, out int radius) || radius is < 0 or > 16384 ||
            !int.TryParse(Edge.Text, out int edge) || edge is < 0 or > 1024 ||
            !int.TryParse(Shadow.Text, out int shadow) || shadow is < 0 or > 1024 ||
            !int.TryParse(Strength.Text, out int opacity) || opacity is < 0 or > 100 ||
            PinContent.Color(EdgeColor.Text) is not { } color || PinContent.Color(ShadowColor.Text) is not { } shade ||
            (Matte.Text.Length != 0 && PinContent.Color(Matte.Text) == null))
            throw new FormatException();
        return radius == 0 && edge == 0 && shadow == 0 && Matte.Text.Length == 0 ? null :
            new OutputStyle(radius, edge, shadow, color, PinContent.Color(Matte.Text), shade, opacity);
    }

    internal static BitmapSource Decorate(BitmapSource bitmap, OutputStyle style, CancellationToken token)
    {
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        var bytes = new byte[CapturedFrame.ByteCount(new(0, 0, w, h))];
        BitmapSource source = bitmap.Format == PixelFormats.Pbgra32 ? bitmap :
            new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
        source.CopyPixels(bytes, w * 4, 0);
        var result = style.Apply(bytes, w, h, token);
        var output = BitmapSource.Create(result.Width, result.Height, 96, 96, PixelFormats.Pbgra32, null,
            result.Pixels, result.Width * 4);
        output.Freeze();
        return output;
    }

    private async void Finish(CaptureAction action)
    {
        if (!IsEnabled || pendingEffect != null)
            return;

        using var lifetime = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs args) => lifetime.Cancel();
        Closed += Cancel;
        IsEnabled = false;
        try
        {
            var style = action is CaptureAction.Ocr or CaptureAction.Scan ? null : ReadStyle();
            var rendered = await Layer.FlattenAsync(lifetime.Token);
            if (style is { } value)
                rendered = await Task.Run(() => Decorate(rendered, value, lifetime.Token), lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            bool complete = await output(action, rendered, lifetime.Token);
            if (complete && !lifetime.IsCancellationRequested)
                Close();
        }
        catch (FormatException)
        {
            Status.Text = "Check output style. Use #RRGGBB, radius 0–16384, border and shadow 0–1024, opacity 0–100.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            CaptureMetrics.Log.OperationFailed(error.HResult);
            Status.Text = "Output failed. Check the file extension, folder permissions or clipboard and try again.";
        }
        finally
        {
            Closed -= Cancel;
            IsEnabled = true;
        }
    }

    private void UndoClick(object sender, RoutedEventArgs e)
    {
        Layer.Undo();
        RefreshHistory();
    }

    private void RedoClick(object sender, RoutedEventArgs e)
    {
        Layer.Redo();
        RefreshHistory();
    }

    private void CancelClick(object sender, RoutedEventArgs e) => Close();
    private void ScanClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.Scan);
    private void ReadClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.Ocr);
    private void UploadClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.Upload);
    private void PinClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.Pin);
    private void QuickSaveClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.QuickSave);
    private void SaveClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.Save);
    private void CopyClick(object sender, RoutedEventArgs e) => Finish(CaptureAction.Copy);
}
