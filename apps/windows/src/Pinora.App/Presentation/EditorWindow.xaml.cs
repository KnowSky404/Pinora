using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class AnnotationState
{
    internal AnnotationLayer.Mark? Preview { get; set; }
    internal AnnotationLayer.Mark? Selected { get; set; }
    internal AnnotationLayer.Mark? Draft { get; set; }
    internal Vector Offset { get; set; }
    internal readonly List<AnnotationSurface> Views = [];
}

internal sealed class AnnotationSurface(AnnotationLayer layer, AnnotationState state) : Canvas
{
    internal AnnotationLayer.Mark? Preview { get => state.Preview; set => state.Preview = value; }
    internal AnnotationLayer.Mark? Selected { get => state.Selected; set => state.Selected = value; }
    internal AnnotationLayer.Mark? Draft { get => state.Draft; set => state.Draft = value; }
    internal Vector Offset { get => state.Offset; set => state.Offset = value; }
    internal void Refresh()
    {
        foreach (var view in state.Views)
        {
            view.Cursor = Cursor;
            view.InvalidateVisual();
        }
    }
    internal double Scale => Math.Max(0.001, Window.GetWindow(this) is PinWindow pin
        ? TransformToAncestor(pin).TransformBounds(new Rect(0, 0, 1, 1)).Width
        : LayoutTransform.Value.M11);

    protected override void OnRender(DrawingContext drawingContext)
    {
        // Move only the outline during lens drag. The old alpha mask belongs to the old patch.
        layer.Draw(drawingContext, Selected, Draft, Selected?.Tool == MarkTool.Magnify ? default : Offset);
        if (Preview != null)
            drawingContext.DrawDrawing(Preview.Drawing);
        if (Selected != null)
        {
            // The selection frame belongs only to the interactive surface, never to the export.
            double scale = Scale;
            var bounds = (Draft ?? Selected).Bounds;
            bounds.Offset(Offset);
            bounds.Inflate(3 / scale, 3 / scale);
            bounds.Intersect(new Rect(1 / scale, 1 / scale, Math.Max(0, Width - 2 / scale), Math.Max(0, Height - 2 / scale)));
            if (bounds.IsEmpty) return;
            drawingContext.DrawRectangle(null, new Pen(Brushes.White, 2 / scale), bounds);
            var pen = new Pen(Brushes.SeaGreen, 1.5 / scale) { DashStyle = DashStyles.Dash };
            drawingContext.DrawRectangle(null, pen, bounds);
            if ((Draft ?? Selected) is { HasHandles: true } shape)
            {
                var handlePen = new Pen(Brushes.SeaGreen, 1.5 / scale);
                for (int i = 0; i < shape.Points.Length; i++)
                    drawingContext.DrawEllipse(Brushes.White, handlePen,
                        shape.Handle(i) + Offset, 4 / scale, 4 / scale);
            }
        }
    }
}

public partial class EditorWindow : Window
{
    private readonly Dictionary<MarkTool, RadioButton> toolButtons = new();
    private readonly AnnotationState drawing = new();
    private AnnotationSurface surface;
    private CancellationTokenSource? pendingEffect;
    private bool finishing;
    private readonly List<Point> points = [];
    private readonly string paletteOrder;
    private static readonly SolidColorBrush[] Palette =
        [Brushes.Crimson, Brushes.Gold, Brushes.DodgerBlue, Brushes.LimeGreen, Brushes.White, Brushes.Black];

    internal AnnotationLayer Layer { get; }
    private readonly Func<CaptureAction, BitmapSource, CancellationToken, Task<bool>> output;
    private readonly CommandKeyState commandKeys;
    private MarkTool Tool { get; set; }

    internal EditorWindow(BitmapSource bitmap, Func<CaptureAction, BitmapSource, CancellationToken, Task<bool>> output,
        CapturePreferences? preferences = null, AnnotationLayer? existing = null, CommandKeyState? commandKeys = null)
    {
        this.commandKeys = commandKeys ?? new();
        this.commandKeys.Attach(this);
        toolbarLayout = preferences?.EffectiveToolbar ?? ToolbarLayout.Default;
        captureShortcut = preferences?.Shortcut?.ToString();
        pinShortcut = preferences?.PinShortcut?.ToString();
        autoExpandTools = preferences?.AutoExpandTools != false;
        defaults = preferences?.DefaultStyle ?? new();
        styles = preferences is { RememberStyles: true, ToolStyles: { } saved } ? new(saved) : new();
        this.output = output;
        InitializeComponent();
        DialogLayout.Track(this, HeaderScroll);
        ApplyShortcut(Undo, "\uE7A7", Ui.Undo, "Ctrl+Z");
        ApplyShortcut(Redo, "\uE7A6", Ui.Redo, "Ctrl+Y", "Ctrl+Shift+Z");
        CommandIcon.ApplyAction(OptionsButton, "\uE713", Ui.Chinese ? "画笔样式与缩放" : "Tool options and zoom");
        CommandIcon.ApplyAction(ExportButton, "\uE790", Ui.OutputStyleAppliedOnExport);
        CommandIcon.ApplyAction(CancelCommand, "\uE711", $"{Ui.Cancel} (Esc)");
        CommandIcon.ApplyAction(ReadCommand, "\uE8D2", Ui.Chinese ? "文字识别 (OCR)" : "Read text (OCR)");
        CommandIcon.ApplyAction(UploadCommand, "\uE898", Ui.ReviewBeforeUploadingToMicroBin);
        CommandIcon.ApplyAction(ScanCommand, "\uE8FE", Ui.Scan);
        ApplyShortcut(PinCommand, "\uE718", Ui.Pin, "Ctrl+T");
        ApplyShortcut(QuickSaveCommand, "\uE896", Ui.QuickSaveToConfiguredFolder, "Ctrl+Shift+S");
        ApplyShortcut(SaveCommand, "\uE74E", Ui.SaveDialog, "Ctrl+S");
        ApplyShortcut(CopyCommand, "\uE8C8", Ui.Copy, "Ctrl+C");
        CommandIcon.MakePrimary(CopyCommand);
        Layer = existing ?? new AnnotationLayer(bitmap);
        surface = CreateSurface(bitmap.PixelWidth, bitmap.PixelHeight);
        Stage.Child = surface;
        DpiChanged += (_, e) => UpdateZoom(e.NewDpi);
        paletteOrder = preferences?.PaletteOrder ?? "012345";
        string[] names = [Ui.Red, Ui.Yellow, Ui.Blue, Ui.Green, Ui.White, Ui.Black];
        ColorsList.ItemsSource = paletteOrder.Select(i => names[i - '0']).ToArray();
        var pickerColors = paletteOrder.Select(i => (names[i - '0'], Palette[i - '0'].Color));
        CustomColor.SetPalette(pickerColors);
        EditColor.SetPalette(pickerColors);
        ColorsList.SelectedIndex = 0;
        ColorsList.SelectionChanged += (_, _) =>
        {
            if (ColorsList.IsKeyboardFocusWithin || ColorsList.IsDropDownOpen)
                UseCustomColor.IsChecked = false;
        };
        CustomColor.TextChanged += (_, _) => RefreshCustomColor();
        UseCustomColor.Checked += (_, _) => RefreshCustomColor();
        UseCustomColor.Unchecked += (_, _) => RefreshCustomColor();
        Pattern.ItemsSource = Enum.GetValues<LinePattern>();
        Pattern.SelectedIndex = 0;
        Angle.ItemsSource = new[] { "0°", "15°", "30°", "45°", "90°", "180°", "270°", "315°", "330°", "345°" };
        Series.ItemsSource = new[] { "1, 2…", "A1…", "B1…", "C1…" };
        Angle.SelectedIndex = Series.SelectedIndex = 0;
        var settings = preferences ?? new CapturePreferences();
        export = (bitmap.PixelWidth, bitmap.PixelHeight, settings.Format, settings.JpegQuality);
        InitializeExport();
        InitializeOptions();
        InitializeSelection();
        CreateDrawingTools(preferences?.StartTool ?? nameof(MarkTool.Arrow));
        Zoom.ItemsSource = new[] { Ui.Fit, "50%", "100%", "200%" };
        Zoom.SelectedIndex = 0;
        RefreshHistory();
        InitializeToolbar();
    }

    internal RadioButton ToolButton(MarkTool tool) => toolButtons[tool];

    private void CreateDrawingTools(string startTool)
    {
        RadioButton? initial = null;
        foreach (MarkTool tool in Enum.GetValues<MarkTool>())
        {
            string key = tool.ToString();
            string label = Ui.Choice(key);
            var button = new RadioButton { Content = CommandIcon.DrawingSymbol(tool) };
            CommandIcon.DescribeAction(button, label);
            AutomationProperties.SetAutomationId(button, $"AnnotationTool{key}");
            button.Checked += (_, _) => SelectTool(tool);
            button.Click += (_, _) => { if (Tool == tool) ReopenToolOptions(); };
            toolButtons.Add(tool, button);
            Commands.Children.Add(button);
            if (key == startTool) initial = button;
        }
        if (initial != null) initial.IsChecked = true;
    }

    private void SelectTool(MarkTool tool)
    {
        // Restoring the previous radio after a rejected switch raises Checked again.
        if (initializedTool && tool == Tool) return;
        if (!CommitCanvasInput() || (Tool == MarkTool.Select && !CommitSelection()) || !FinishPath())
        {
            ToolButton(Tool).IsChecked = true;
            return;
        }
        bool expanded = autoExpandTools || initializedTool && HeaderScroll.Visibility == Visibility.Visible &&
            ExportOptions.Visibility != Visibility.Visible;
        RememberTool();
        ClearSelection();
        Tool = tool;
        foreach (var view in drawing.Views)
            view.Cursor = tool switch { MarkTool.Select => Cursors.Arrow, MarkTool.Text => Cursors.IBeam, _ => Cursors.Cross };
        if (tool == MarkTool.Select) surface.Focus();
        EffectSize.Maximum = Tool == MarkTool.Magnify ? 8 : 128;
        RestoreTool(tool);
        ConfigureDrawingOptions();
        ShowDetails(expanded && (HasStyle(tool) || tool == MarkTool.Select));
        Status.Text = inline ? "" : ToolHint(tool);
        UpdateCompletionHint();
        UpdateGroupSelection();
    }

    private static string ToolHint(MarkTool tool) => tool switch
    {
        MarkTool.Select => Ui.PickMark,
        MarkTool.Text => Ui.PlaceText,
        MarkTool.Eraser => Ui.ClickAMarkToRemoveIt,
        MarkTool.Magnify => Ui.DragToMagnifyTheCenterOf,
        MarkTool.AreaBrush => Ui.DrawAClosedAreaToFill,
        MarkTool.Polyline => Ui.Chinese ? "单击添加顶点，双击、按 Enter 或切换工具完成。Esc 取消。"
            : "Click to add points. Double-click, press Enter or switch tools to finish. Esc cancels.",
        MarkTool.Number => Ui.PlaceStep,
        MarkTool.Blur or MarkTool.Mosaic => Ui.DragToApplyForSensitiveData,
        MarkTool.Redact => Ui.DragToCoverPixelsWithSolid,
        _ => Ui.DragOnTheImageToDraw
    };

    private void ZoomChanged(object sender, SelectionChangedEventArgs e) => UpdateZoom();
    private void ViewportChanged(object sender, SizeChangedEventArgs e) => UpdateZoom();

    private void UpdateZoom() => UpdateZoom(VisualTreeHelper.GetDpi(this));

    internal void UpdateZoom(DpiScale dpi)
    {
        if (inline) return;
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

    private static Point Position(AnnotationSurface view, MouseEventArgs e)
    {
        var point = e.GetPosition(view);
        return new Point(Math.Clamp(point.X, 0, view.Width), Math.Clamp(point.Y, 0, view.Height));
    }

    private bool PrepareDrawing(AnnotationSurface view)
    {
        if (!CommitCanvasInput()) return false;
        surface = view;
        surface.Focus();
        if (UseCustomColor.IsEnabled && UseCustomColor.IsChecked == true && !CustomColor.IsValid &&
            Tool is not (MarkTool.Select or MarkTool.Eraser or MarkTool.Redact))
        {
            if (HasPolylineDraft)
            {
                Preview(); // The rejected click must not leave its hover segment behind.
                CorrectPathColor();
            }
            else CustomColor.FocusInput();
            return false;
        }
        return true;
    }

    internal void BeginAt(AnnotationSurface view, Point point, Point windowPoint, int clicks)
    {
        if (!PrepareDrawing(view)) return;
        if (Tool == MarkTool.Polyline)
        {
            Vertex(point, clicks > 1);
            return;
        }
        if (Tool == MarkTool.Select || (Tool == MarkTool.Text && Layer.Hit(point)?.Tool == MarkTool.Text))
        {
            SelectButton.IsChecked = true;
            BeginSelection(point, windowPoint, clicks);
            return;
        }
        if (Tool == MarkTool.Eraser)
        {
            try
            {
                Layer.Erase(point);
                Status.Text = Ui.ClickAMarkToRemoveIt;
            }
            catch (InvalidOperationException error)
            {
                Status.Text = error.Message;
            }
            RefreshHistory();
            return;
        }
        if (Tool is MarkTool.Text or MarkTool.Number)
        {
            StartCanvasInput(point);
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
        var view = (AnnotationSurface)sender;
        if (view != surface && (!HasPolylineDraft || surface.IsMouseCaptured)) return;
        if (HasPolylineDraft)
        {
            // A hover on another display changes the preview, not the keyboard return target.
            points.Add(Position(view, e));
            try { Preview(); }
            finally { points.RemoveAt(points.Count - 1); }
            return;
        }
        if (Tool == MarkTool.Select)
        {
            if (surface.IsMouseCaptured)
                PreviewMove(e.GetPosition(Window.GetWindow(surface) ?? this));
            return;
        }
        if (!surface.IsMouseCaptured || points.Count == 0)
            return;

        Point point = Position(view, e);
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

    internal void Vertex(Point point, bool finish)
    {
        if (!finish && points.Count >= 512)
        {
            ShowPathStatus(Ui.Chinese ? "已达 512 个顶点，请按 Enter 完成。" : "512 vertices reached. Press Enter to finish.");
            return;
        }
        if (points.Count == 0 || (points[^1] != point && !finish))
            points.Add(point);
        UpdateHistoryButtons();
        ShowPathStatus();
        if (finish) FinishPath();
        else Preview();
    }

    private void RemoveVertex()
    {
        if (points.Count <= 1) ResetPreview();
        else
        {
            points.RemoveAt(points.Count - 1);
            ShowPathStatus();
            Preview();
        }
    }

    private void ShowPathStatus(string message = "")
    {
        Status.Text = !inline && !HasPolylineDraft ? ToolHint(Tool) : message;
        UpdateCompletionHint();
    }

    private void CorrectPathColor()
    {
        ShowDetails(true);
        ShowPathStatus(Ui.InvalidHexColor);
        // A collapsed panel may not have attached the inner TextBox yet.
        // Finish layout here so focus is correct before the next keystroke.
        HeaderScroll.UpdateLayout();
        CustomColor.FocusInput();
        CustomColor.BringIntoView();
    }

    private bool FinishPath()
    {
        if (!HasPolylineDraft) return true;
        try
        {
            // Remove any hover segment even if the draft cannot be committed yet.
            Preview();
            if (UseCustomColor.IsChecked == true && !CustomColor.IsValid)
            {
                CorrectPathColor();
                return false;
            }
            if (points.Count < 2)
            {
                ShowPathStatus(Ui.Chinese ? "折线需要至少两个顶点。按 Esc 取消。" : "Add a second point or press Esc to cancel.");
                return false;
            }
            Layer.Add(Tool, surface.Preview!);
            ResetPreview();
            RefreshHistory();
            return true;
        }
        catch (InvalidOperationException error)
        {
            ShowPathStatus(error.Message + (Ui.Chinese ? " 按 Esc 放弃当前折线。" : " Press Esc to discard the current polyline."));
            return false;
        }
    }

    // ElementName bindings into the original Window break when the panel is hosted by an overlay.
    private void UpdateCustomColorVisibility() =>
        CustomColor.Visibility = ShowWhen(UseCustomColor.Visibility == Visibility.Visible && UseCustomColor.IsChecked == true);

    private void RefreshCustomColor()
    {
        UpdateCustomColorVisibility();
        if (Tool == MarkTool.Polyline && points.Count > 0 &&
            (UseCustomColor.IsChecked != true || CustomColor.IsValid))
        {
            if (Status.Text == Ui.InvalidHexColor) ShowPathStatus();
            Preview();
        }
    }

    private AnnotationLayer.Mark CreatePreview(List<Point> positions)
    {
        Layer.Series = Series.SelectedIndex > 0 ? ((char)('A' + Series.SelectedIndex - 1)).ToString() : "";
        var color = UseCustomColor.IsEnabled && UseCustomColor.IsChecked == true && CustomColor.PreviewColor is { } custom
            ? HexColorField.FrozenBrush(custom) : Palette[paletteOrder[ColorsList.SelectedIndex] - '0'];
        return Layer.Create(Tool, positions, color, Stroke.Value, "",
            Pattern.Visibility == Visibility.Visible ? (LinePattern)Pattern.SelectedItem : LinePattern.Solid,
            EllipseMask.IsChecked == true, int.Parse(((string)Angle.SelectedItem)[..^1]),
            FontFace.SelectedValue as string ?? AnnotationLayer.DefaultFont);
    }

    private void Preview()
    {
        surface.Preview = CreatePreview(points);
        surface.Refresh();
    }

    private void End(object sender, MouseButtonEventArgs e)
    {
        if (!surface.IsMouseCaptured)
            return;
        try
        {
            Move(sender, e);
            if (Tool == MarkTool.Select)
            {
                if (handle >= 0)
                {
                    handle = -1;
                    if (!CommitSelection()) surface.Draft = null;
                }
                else MoveSelection(surface.Offset);
                return;
            }
            if (Tool is MarkTool.Blur or MarkTool.Mosaic or MarkTool.Magnify)
            {
                var area = new Rect(points[0], points[^1]);
                surface.ReleaseMouseCapture();
                _ = ApplyEffectAsync(area);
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

    private async Task<bool> ApplyEffectAsync(Rect area, AnnotationLayer.Mark? original = null, Vector movement = default)
    {
        if (pendingEffect != null || area.Width <= 0 || area.Height <= 0)
            return false;
        using var request = new CancellationTokenSource();
        pendingEffect = request;
        void Cancel(object? sender, EventArgs e) => request.Cancel();
        Closed += Cancel;
        Focus();
        Workspace.IsEnabled = false;
        Status.Text = Ui.ApplyingEffectEscToCancel;
        try
        {
            if (original == null)
                await Layer.ApplyEffect(Tool, area, (int)EffectSize.Value, EllipseMask.IsChecked == true, request.Token);
            else
            {
                if (movement != default)
                    await Layer.MoveLens(original, movement, (int)EditEffectSize.Value, EditEllipse.IsChecked == true, request.Token);
                else await Layer.EditEffect(original, (int)EditEffectSize.Value, EditEllipse.IsChecked == true, request.Token);
                ClearSelection();
            }
            Status.Text = Ui.EffectAppliedForSensitiveContentUse;
            return true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            Status.Text = Ui.EffectCancelled;
            return false;
        }
        catch (Exception error)
        {
            CaptureMetrics.Log.OperationFailed(error.HResult);
            Status.Text = error is InvalidOperationException ? error.Message : Ui.CouldNotApplyEffectTryA;
            return false;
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
        if (handle >= 0) surface.Draft = null;
        handle = -1;
        surface.Offset = default;
        points.Clear();
        if (Tool == MarkTool.Polyline)
        {
            UpdateHistoryButtons();
            ShowPathStatus();
        }
        surface.Preview = null;
        surface.Refresh();
    }

    private bool HasPolylineDraft => Tool == MarkTool.Polyline && points.Count > 0;

    private AnnotationHistoryState HistoryState => new(Layer.CanUndo, Layer.CanRedo, HasPolylineDraft);
    private bool CanRedoAnnotation => HistoryState.CanRedo && !HasCanvasMark && !HasSelectionDraft;

    private void UpdateHistoryButtons()
    {
        Undo.IsEnabled = HistoryState.CanUndo || HasCanvasMark;
        Redo.IsEnabled = CanRedoAnnotation;
    }

    private void RefreshHistory()
    {
        UpdateHistoryButtons();
        surface.Refresh();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        bool repeat = commandKeys.IsRepeat(e);
        if (!HandleLocalInput(e, repeat)) HandleEditorKey(e, repeat);
    }

    private AnnotationSurface? FocusedCanvas =>
        Keyboard.FocusedElement is AnnotationSurface { IsVisible: true } view && drawing.Views.Contains(view) ? view : null;

    private void HandleEditorKey(KeyEventArgs e, bool repeat)
    {
        if (ShortcutKeys.EventKey(e) == Key.E && Keyboard.Modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not (TextBox or ComboBox) &&
            pendingEffect == null && Mouse.Captured == null && Workspace.IsEnabled)
        {
            e.Handled = true;
            if (!repeat) ToggleToolDetails();
            return;
        }
        if ((repeat || Keyboard.Modifiers != ModifierKeys.None) && (e.Key == Key.Escape ||
            e.Key is Key.Enter or Key.Space && Keyboard.FocusedElement is System.Windows.Controls.Primitives.ButtonBase))
        {
            e.Handled = true;
            return;
        }
        if (pendingEffect != null)
        {
            if (e.Key == Key.Escape)
                pendingEffect.Cancel();
            e.Handled = true;
            return;
        }
        if (e.OriginalSource is TextBox input && HexColorField.Owns(input) && e.Key is not (Key.Escape or Key.Enter)) return;
        if (Tool == MarkTool.Polyline && points.Count > 0 && e.Key is Key.Escape or Key.Back or Key.Enter)
        {
            if (e.Key == Key.Escape) ResetPreview();
            else if (e.Key == Key.Back) RemoveVertex();
            else FinishPath();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (surface.IsMouseCaptured)
                surface.ReleaseMouseCapture();
            else if (surface.Selected != null)
                ClearSelection();
            else
                Close();
            e.Handled = true;
            return;
        }
        if (HandleSelectionKey(e, repeat))
        {
            e.Handled = true;
            return;
        }
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.FocusedElement is TextBox || surface.IsMouseCaptured || !Workspace.IsEnabled)
            return;
        if (e.Key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift && !e.IsRepeat &&
            Mouse.Captured == null && !AnnotationMenu.IsOpen && Workspace.IsVisible &&
            FocusedCanvas is { } canvas && e.OriginalSource == canvas &&
            Window.GetWindow(canvas) != Window.GetWindow(Workspace))
        {
            surface = canvas;
            e.Handled = Workspace.MoveFocus(new TraversalRequest(modifiers == ModifierKeys.Shift
                ? FocusNavigationDirection.Last : FocusNavigationDirection.First));
            return;
        }
        if (e.Key == Key.Space && modifiers == ModifierKeys.None && !e.IsRepeat && Mouse.Captured == null &&
            Tool is MarkTool.Text or MarkTool.Number or MarkTool.Select &&
            FocusedCanvas is { } view && e.OriginalSource == view)
        {
            e.Handled = true;
            if (!PrepareDrawing(view)) return;
            if (Tool == MarkTool.Select) SelectNextLabel();
            else StartCanvasInput();
            return;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (e.Key == Key.Z)
            {
                History(true);
                RefreshHistory();
            }
            else if (e.Key == Key.S)
            {
                if (!repeat) Finish(CaptureAction.QuickSave);
            }
            else return;
            e.Handled = true;
            return;
        }
        if (modifiers != ModifierKeys.Control)
            return;

        switch (e.Key)
        {
            case Key.Z: History(false); break;
            case Key.Y: History(true); break;
            case Key.T: if (!repeat) Finish(CaptureAction.Pin); break;
            case Key.C: if (!repeat) Finish(CaptureAction.Copy); break;
            case Key.S: if (!repeat) Finish(CaptureAction.Save); break;
            default: return;
        }
        e.Handled = true;
        RefreshHistory();
    }

    internal static BitmapSource Decorate(BitmapSource bitmap, OutputStyle style, CancellationToken token)
    {
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        token.ThrowIfCancellationRequested();
        BitmapSource source = bitmap.Format == PixelFormats.Pbgra32 ? bitmap :
            new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
        var result = style.ApplyRows(w, h, token, (y, rows, buffer) =>
            source.CopyPixels(new Int32Rect(0, y, w, rows), buffer, w * 4, 0));
        token.ThrowIfCancellationRequested();
        var output = BitmapSource.Create(result.Width, result.Height, 96, 96, PixelFormats.Pbgra32, null,
            result.Pixels, result.Width * 4);
        output.Freeze();
        return output;
    }

    private async void Finish(CaptureAction action)
    {
        if (!IsEnabled || finishing || pendingEffect != null || surface.IsMouseCaptured || !CommitCanvasInput())
            return;

        using var lifetime = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs args) => lifetime.Cancel();
        Closed += Cancel;
        finishing = true;
        try
        {
            if (UnappliedEffect is { } patch)
            {
                if (!ConfirmEffectChanges() || lifetime.IsCancellationRequested) return;
                if (!await ApplyEffectAsync(patch.Bounds, patch)) return;
                lifetime.Token.ThrowIfCancellationRequested();
            }
            if (!CommitSelection() || !FinishPath()) return;
            OutputStyle? style = null;
            if (!applyToPin && action is not (CaptureAction.Ocr or CaptureAction.Scan) && !ReadExport(out style, action))
            {
                Status.Text = ExportSummary.Text;
                return;
            }
            IsEnabled = false;
            var rendered = await Layer.FlattenAsync(lifetime.Token);
            if (style is { } value)
                rendered = await Task.Run(() => Decorate(rendered, value, lifetime.Token), lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            bool complete = await output(action, rendered, lifetime.Token);
            if (complete && !lifetime.IsCancellationRequested)
            {
                Accepted = true;
                Close();
            }
        }
        catch (FormatException)
        {
            Status.Text = Ui.CheckOutputStyleUseRRGGBBRadius;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            CaptureMetrics.Log.OperationFailed(error.HResult);
            Status.Text = Ui.OutputFailedCheckTheFileExtension;
        }
        finally
        {
            Closed -= Cancel;
            IsEnabled = true;
            finishing = false;
        }
    }

    private void UndoClick(object sender, RoutedEventArgs e)
    {
        History(false);
        RefreshHistory();
    }

    private void RedoClick(object sender, RoutedEventArgs e)
    {
        History(true);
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
