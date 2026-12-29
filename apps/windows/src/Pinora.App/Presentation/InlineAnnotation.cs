using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed partial class SelectionSession
{
    internal Func<Selection, BitmapSource, EditorWindow>? CreateEditor { get; set; }
    internal PixelRect? EditedBounds { get; private set; }
    internal Dictionary<string, AnnotationPreset>? EditedStyles { get; private set; }
    private EditorWindow? inlineEditor;
    private CancellationTokenSource? pendingCrop;

    internal async Task BeginAnnotation(Selection choice, Func<Selection, BitmapSource, EditorWindow> create)
    {
        loading = true;
        revision++;
        try
        {
            var host = ActionWindow();
            var source = WholeDisplay(choice.Bounds) ?? await CropForAnnotation(choice.Bounds);
            if (disposed || completion.Task.IsCompleted) return;
            var editor = inlineEditor = create(choice, source);
            editor.Closed += (_, _) =>
            {
                inlineEditor = null;
                loading = false;
                if (disposed || completion.Task.IsCompleted) return;
                EditedStyles = editor.StyleSnapshot();
                if (editor.Accepted)
                {
                    EditedBounds = choice.Bounds;
                    completion.TrySetResult(null);
                    return;
                }
                foreach (var window in windows) window.EndAnnotation();
                ShowActions();
            };
            SetProbing(false);
            foreach (var window in windows)
                window.BeginAnnotation(editor, choice.Bounds, window == host);
            host.Activate();
            editor.FocusDrawing();
        }
        catch (Exception error)
        {
            loading = false;
            completion.TrySetException(error);
        }
    }

    private async Task<BitmapSource> CropForAnnotation(PixelRect bounds)
    {
        var snapshot = frames;
        using var request = pendingCrop = new CancellationTokenSource();
        var token = request.Token;
        try { return await Task.Run(() => FrameBitmap.Crop(snapshot, bounds, token), token); }
        finally { pendingCrop = null; }
    }

    // A topmost overlay must not obscure a Save dialog, OCR results or upload review.
    internal async Task<bool> WithoutOverlays(Func<Task<bool>> output)
    {
        bool complete = false;
        try
        {
            foreach (var window in windows) window.Hide();
            complete = await output();
            return complete;
        }
        finally
        {
            if (!complete && !disposed && !completion.Task.IsCompleted)
            {
                foreach (var window in windows) window.Show();
                ActionWindow().Activate();
                inlineEditor?.FocusDrawing();
            }
        }
    }
}

internal sealed partial class OverlayWindow
{
    private EditorWindow? inlineEditor;
    private readonly Canvas annotations = new() { ClipToBounds = true, UseLayoutRounding = false };
    private Point? toolbarPosition;
    private StackPanel ToolbarItems => (StackPanel)((ScrollViewer)toolbar.Child).Content;

    internal void BeginAnnotation(EditorWindow editor, PixelRect area, bool host)
    {
        inlineEditor = editor;
        CloseCaptureMenus();
        surface.ReserveToolbar(default);
        Note("");
        surface.IsHitTestVisible = false;
        if (!Display.Intersect(area).IsEmpty)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var view = editor.AttachDrawing(dpi, host);
            Canvas.SetLeft(view, (area.X - Display.X) / dpi.DpiScaleX);
            Canvas.SetTop(view, (area.Y - Display.Y) / dpi.DpiScaleY);
            annotations.Children.Add(view);
            var edge = new Border
            {
                Width = area.Width / dpi.DpiScaleX, Height = area.Height / dpi.DpiScaleY,
                BorderThickness = new Thickness(surface.Outline.Thickness / dpi.DpiScaleX),
                BorderBrush = surface.Outline.Brush, IsHitTestVisible = false
            };
            Canvas.SetLeft(edge, Canvas.GetLeft(view));
            Canvas.SetTop(edge, Canvas.GetTop(view));
            annotations.Children.Add(edge);
            ((Grid)Content).Children.Insert(1, annotations);
        }
        if (!host) return;
        buttons.Visibility = Visibility.Collapsed;
        ToolbarItems.Children.Add(editor.InlineTools());
        // A full-screen selection leaves no free space outside the image.
        var grip = editor.AddToolbarGrip();
        Point start = default;
        grip.MouseLeftButtonDown += (_, e) =>
        {
            if (grip.CaptureMouse()) start = e.GetPosition(toolbar);
            e.Handled = true;
        };
        grip.MouseMove += (_, e) =>
        {
            if (!grip.IsMouseCaptured) return;
            toolbarPosition = e.GetPosition(this) - (Vector)start;
            PositionToolbar(toolbar.RenderSize);
        };
        grip.MouseLeftButtonUp += (_, _) => grip.ReleaseMouseCapture();
        void FitPalette(object? sender, SizeChangedEventArgs? e)
        {
            toolbar.MaxWidth = Math.Min(ActualWidth, 810);
            editor.FitToolbar(toolbar.MaxWidth);
        }
        FitPalette(null, null);
        SizeChanged += FitPalette;
        editor.Closed += (_, _) => SizeChanged -= FitPalette;
        toolbar.MaxHeight = ActualHeight;
        toolbar.Measure(RenderSize);
        PositionToolbar(toolbar.DesiredSize);
    }

    internal void EndAnnotation()
    {
        if (inlineEditor == null) return;
        toolbarPosition = null;
        if (inlineEditor.Workspace.Parent == ToolbarItems) ToolbarItems.Children.Remove(inlineEditor.Workspace);
        annotations.Children.Clear();
        ((Grid)Content).Children.Remove(annotations);
        inlineEditor = null;
        surface.IsHitTestVisible = true;
        buttons.Visibility = Visibility.Visible;
    }
}

public partial class EditorWindow
{
    private bool inline;
    internal bool Accepted { get; private set; }

    private AnnotationSurface CreateSurface(double width, double height)
    {
        var view = new AnnotationSurface(Layer, drawing)
        {
            Width = width, Height = height, Focusable = true, Cursor = Cursors.Cross, ClipToBounds = true
        };
        drawing.Views.Add(view);
        view.GotKeyboardFocus += (_, _) => UpdateCompletionHint();
        view.LostKeyboardFocus += (_, _) => UpdateCompletionHint();
        view.MouseLeftButtonDown += (sender, e) =>
        {
            if (e.OriginalSource != view) return;
            var point = e.GetPosition(view);
            BeginAt(view, new(Math.Clamp(point.X, 0, view.Width), Math.Clamp(point.Y, 0, view.Height)),
                e.GetPosition(Window.GetWindow(view) ?? this), e.ClickCount);
            e.Handled = true;
        };
        view.MouseMove += (sender, e) =>
        {
            if (surface != view && !surface.IsMouseCaptured && Tool == MarkTool.Polyline)
                surface = view;
            if (view == surface) Move(sender, e);
        };
        view.MouseLeftButtonUp += End;
        view.LostMouseCapture += (_, e) => { if (e.OriginalSource == view) ResetPreview(); };
        view.MouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource != view) return;
            if (canvasInput != null) CancelCanvasInput();
            else if (Tool == MarkTool.Polyline) ResetPreview();
            else view.ReleaseMouseCapture();
        };
        return view;
    }

    internal void FocusDrawing() => surface.Focus();

    internal AnnotationSurface AttachDrawing(DpiScale dpi, bool host)
    {
        inline = true;
        Stage.Child = null;
        var view = host ? surface : CreateSurface(surface.Width, surface.Height);
        view.Cursor = surface.Cursor;
        view.LayoutTransform = new ScaleTransform(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY);
        view.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = Workspace });
        return view;
    }

    private readonly WrapPanel swatches = new() { VerticalAlignment = VerticalAlignment.Center };

    private void AddInlinePalette()
    {
        ColorsList.Visibility = Visibility.Collapsed;
        DrawingOptions.Children.Insert(0, swatches);
        for (int i = 0; i < paletteOrder.Length; i++)
        {
            int index = i;
            var sample = new System.Windows.Shapes.Ellipse
            {
                Width = 17, Height = 17, Fill = Palette[paletteOrder[i] - '0'], StrokeThickness = 1
            };
            sample.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Outline");
            var ring = new Border { CornerRadius = new CornerRadius(12), Width = 24, Height = 24,
                BorderThickness = new Thickness(1.5), Child = sample };
            var button = new Button
            {
                Width = 28, Height = 30, Padding = new Thickness(0), Margin = new Thickness(0),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent, Content = ring
            };
            CommandIcon.DescribeAction(button, (string)ColorsList.Items[i]);
            button.Click += (_, _) =>
            {
                UseCustomColor.IsChecked = false;
                ColorsList.SelectedIndex = index;
                FocusDrawing();
            };
            void MarkSelected()
            {
                bool current = UseCustomColor.IsChecked != true && ColorsList.SelectedIndex == index;
                if (current) ring.SetResourceReference(Border.BorderBrushProperty, "ToolbarEmphasis");
                else ring.ClearValue(Border.BorderBrushProperty);
                AutomationProperties.SetItemStatus(button,
                    current ? (Ui.Chinese ? "已选中" : "Selected") : "");
            }
            ColorsList.SelectionChanged += (_, _) => MarkSelected();
            UseCustomColor.Checked += (_, _) => MarkSelected();
            UseCustomColor.Unchecked += (_, _) => MarkSelected();
            MarkSelected();
            swatches.Children.Add(button);
        }
    }

    private bool applyToPin;
    private readonly Button toolsToggle = new();

    internal TextBlock AddToolbarGrip()
    {
        var grip = new TextBlock
        {
            Text = "\u283F", FontFamily = new FontFamily("Segoe UI Symbol"),
            FontSize = 14, Padding = new Thickness(4, 8, 6, 8), Cursor = Cursors.SizeAll,
            Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
        };
        grip.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        CommandIcon.Describe(grip, Ui.Chinese ? "拖动标注栏" : "Drag annotation toolbar");
        Commands.Children.Insert(0, grip);
        return grip;
    }

    internal FrameworkElement InlineTools(bool pin = false)
    {
        inline = true;
        applyToPin = pin;
        Content = null;
        Viewport.Visibility = Zoom.Visibility = Visibility.Collapsed;
        Workspace.LastChildFill = false;
        Workspace.SetResourceReference(Panel.BackgroundProperty, "ToolbarSurface");
        Workspace.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, new FontFamily("Segoe UI, Microsoft YaHei UI"));
        Workspace.SetValue(System.Windows.Documents.TextElement.FontSizeProperty, 13d);
        Workspace.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "ToolbarInk");
        var commands = (Border)Commands.Parent;
        Workspace.Children.Remove(commands);
        Workspace.Children.Insert(0, commands);
        DockPanel.SetDock(commands, Dock.Top);
        commands.HorizontalAlignment = HorizontalAlignment.Center;
        commands.Margin = commands.Padding = new Thickness(0);
        commands.BorderThickness = new Thickness(0);
        HeaderScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var details = (StackPanel)HeaderScroll.Content;
        var rule = new Border { Height = 1, Margin = new Thickness(4, 4, 4, 3), IsHitTestVisible = false };
        rule.SetResourceReference(Border.BackgroundProperty, "ToolbarRule");
        details.Children.Insert(0, rule);
        ToolStripFrame.Margin = new Thickness(0);
        ToolStripFrame.Padding = new Thickness(2, 0, 2, 0);
        ToolStripFrame.CornerRadius = new CornerRadius(9);
        ToolStripFrame.BorderThickness = new Thickness(0);
        ToolStripFrame.SetResourceReference(Border.BackgroundProperty, "ToolbarSurface");
        // Leave a compact tool hint on the second line when neither options panel is open.
        AddInlinePalette();
        ConfigureDrawingOptions();
        ShowDetails(HeaderScroll.Visibility == Visibility.Visible);
        Status.Margin = new Thickness(6, 3, 6, 4);
        Status.FontSize = 12;
        Status.TextAlignment = TextAlignment.Center;
        Status.Text = "";
        Status.Style = new Style(typeof(TextBlock))
        {
            Triggers = { new Trigger { Property = TextBlock.TextProperty, Value = "",
                Setters = { new Setter(VisibilityProperty, Visibility.Collapsed) } } }
        };
        foreach (var (tool, button) in toolButtons)
        {
            if (ToolHint(tool) is { Length: > 0 } hint)
                CommandIcon.DescribeAction(button, AutomationProperties.GetName(button), $"{button.ToolTip}\n{hint}");
        }
        if (pin)
        {
            CommandIcon.ApplyAction(PinCommand, "\uE73E", Ui.Chinese ? "应用到当前贴图 (Enter / Ctrl+T)" : "Apply to pin (Enter / Ctrl+T)");
            CopyCommand.ClearValue(StyleProperty);
            CopyCommand.BorderThickness = new Thickness(0);
            CopyCommand.Margin = new Thickness(1);
            CommandIcon.MakePrimary(PinCommand);
        }
        else
        {
            CommandIcon.ApplyAction(CancelCommand, "\uE72B", Ui.Chinese ? "返回选区，放弃标注 (Esc)" : "Discard annotations and return (Esc)");
            CommandIcon.ApplyAction(CopyCommand, "\uE73E", Ui.Chinese ? "完成并复制 (Enter)" : "Done and copy (Enter)");
            CommandIcon.MakePrimary(CopyCommand);
        }
        ProjectToolbar();
        IsEnabledChanged += (_, _) =>
        {
            Workspace.IsEnabled = IsEnabled;
            if (IsEnabled && !Accepted && surface.IsVisible) FocusDrawing();
        };
        return Workspace;
    }

    private static void UpdatePanelState(Button button, FrameworkElement panel)
    {
        if (panel.IsVisible)
            button.SetResourceReference(BackgroundProperty, "ToolbarSelected");
        else
            button.ClearValue(BackgroundProperty);
    }

    private void UpdateActiveHint()
    {
        if (!inline)
        {
            ToolStripFrame.Visibility = Options.Visibility;
            return;
        }
        bool hint = Tool != MarkTool.Select && Options.Visibility != Visibility.Visible &&
            ExportOptions.Visibility != Visibility.Visible;
        ToolStripFrame.Visibility = hint || Options.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        ActiveToolHint.Visibility = hint ? Visibility.Visible : Visibility.Collapsed;
        if (hint) ActiveToolHint.Text = $"{Ui.Choice(Tool.ToString())}  ·  {ToolHint(Tool)}";
    }

    private void UpdateToolsToggle()
    {
        bool expanded = HeaderScroll.Visibility == Visibility.Visible;
        CommandIcon.ApplyAction(toolsToggle, expanded ? "\uE70E" : "\uE70D", expanded
            ? (Ui.Chinese ? "收起工具详情 (E)" : "Collapse tool details (E)")
            : (Ui.Chinese ? "展开工具详情 (E)" : "Expand tool details (E)"));
        // Direction conveys expansion. Keep the accent reserved for the active tool.
        AutomationProperties.SetItemStatus(toolsToggle, expanded
            ? (Ui.Chinese ? "已展开" : "Expanded") : (Ui.Chinese ? "已收起" : "Collapsed"));
    }

    internal void InlineKey(KeyEventArgs e)
    {
        if (!IsEnabled) { e.Handled = true; return; }
        if (HandleLocalInput(e)) return;
        HandleEditorKey(e);
        if (e.Handled || e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None ||
            Keyboard.FocusedElement is TextBox or System.Windows.Controls.Primitives.ButtonBase or ComboBox || surface.IsMouseCaptured) return;
        e.Handled = true;
        if (!e.IsRepeat) Finish(applyToPin ? CaptureAction.Pin : CaptureAction.Copy);
    }
}
