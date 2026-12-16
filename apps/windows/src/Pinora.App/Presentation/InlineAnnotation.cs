using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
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

    private async void BeginAnnotation(Selection choice, Func<Selection, BitmapSource, EditorWindow> create, MarkTool? initialTool)
    {
        loading = true;
        revision++;
        var snapshot = frames;
        var host = ActionWindow();
        try
        {
            var source = WholeDisplay(choice.Bounds) ?? await Task.Run(() => FrameBitmap.Crop(snapshot, choice.Bounds));
            if (disposed || completion.Task.IsCompleted) return;
            var editor = inlineEditor = create(choice, source);
            if (initialTool is { } selected) editor.ChooseTool(selected);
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
            probing = false;
            ProbePoint = null;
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
        HideProbe();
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
        groups.Close();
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
        toolbar.MaxWidth = Math.Min(ActualWidth, 810);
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
            Width = width, Height = height, Focusable = true, Cursor = Cursors.Cross
        };
        drawing.Views.Add(view);
        view.MouseLeftButtonDown += (sender, e) =>
        {
            surface = view;
            Begin(sender, e);
        };
        view.MouseMove += (sender, e) =>
        {
            if (surface != view && !surface.IsMouseCaptured && Tool == MarkTool.Polyline)
                surface = view;
            if (view == surface) Move(sender, e);
        };
        view.MouseLeftButtonUp += End;
        view.LostMouseCapture += (_, _) => ResetPreview();
        view.MouseRightButtonDown += (_, _) =>
        {
            if (Tool == MarkTool.Polyline) ResetPreview();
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

    private readonly StackPanel swatches = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock widthValue = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 24 };

    private void AddInlinePalette()
    {
        ColorsList.Visibility = Visibility.Collapsed;
        DrawingOptions.Children.Insert(0, swatches);
        Stroke.AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft;
        widthValue.SetBinding(TextBlock.TextProperty, new Binding(nameof(Stroke.Value))
            { Source = Stroke, StringFormat = "{0:0}" });
        DrawingOptions.Children.Insert(DrawingOptions.Children.IndexOf(Stroke) + 1, widthValue);
        for (int i = 0; i < paletteOrder.Length; i++)
        {
            int index = i;
            var sample = new System.Windows.Shapes.Ellipse
            {
                Width = 16, Height = 16, Fill = Palette[paletteOrder[i] - '0'], StrokeThickness = 1
            };
            sample.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Outline");
            var button = new Button
            {
                Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(1),
                Background = Brushes.Transparent, Content = sample
            };
            CommandIcon.Describe(button, (string)ColorsList.Items[i]);
            button.Click += (_, _) => { ColorsList.SelectedIndex = index; FocusDrawing(); };
            void MarkSelected()
            {
                bool current = ColorsList.SelectedIndex == index;
                button.BorderThickness = new Thickness(current ? 1 : 0);
                button.SetResourceReference(BorderBrushProperty, "Emphasis");
                System.Windows.Automation.AutomationProperties.SetItemStatus(button,
                    current ? (Ui.Chinese ? "已选中" : "Selected") : "");
            }
            ColorsList.SelectionChanged += (_, _) => MarkSelected();
            MarkSelected();
            swatches.Children.Add(button);
        }
    }

    private void UpdateInlineOptions()
    {
        OptionsButton.IsEnabled = HasStyle(Tool);
        Options.Visibility = OptionsButton.IsEnabled && expandInlineStyle && ExportOptions.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        swatches.Visibility = Stroke.Visibility = WidthLabel.Visibility = widthValue.Visibility =
            Stroke.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Angle.Visibility = Angle.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly ToolbarGroups commandGroups = new();
    internal void ChooseTool(MarkTool tool) => ((RadioButton)Tools.Children[(int)tool]).IsChecked = true;

    private void ArrangeInlineCommands(bool pin)
    {
        commandGroups.Arrange(Commands, toolbarOverrides, ("Back", CancelCommand), ("Undo", Undo), ("Redo", Redo),
            ("Style", OptionsButton), ("Export", ExportButton), ("Ocr", ReadCommand), ("Scan", ScanCommand),
            ("Upload", UploadCommand), ("QuickSave", QuickSaveCommand), ("Save", SaveCommand),
            (pin ? "Copy" : "Pin", pin ? CopyCommand : PinCommand), ("Done", pin ? PinCommand : CopyCommand));
        DockPanel.SetDock(commandGroups.Panel, Dock.Top);
        Workspace.Children.Insert(1, commandGroups.Panel);
        int slot = Commands.Children.IndexOf(toolsToggle) + 1;
        foreach (var tool in Enum.GetValues<MarkTool>())
        {
            if (!ToolbarLayout.Primary(tool.ToString(), toolbarOverrides)) continue;
            var radio = (RadioButton)Tools.Children[(int)tool];
            radio.Visibility = Visibility.Collapsed;
            var shortcut = ToolbarGroups.DrawingButton(tool);
            shortcut.ToolTip = radio.ToolTip;
            shortcut.Click += (_, _) =>
            {
                commandGroups.Close();
                ChooseTool(tool);
                if (HeaderScroll.Visibility != Visibility.Visible) ToggleInlineTools();
            };
            void Highlight()
            {
                if (radio.IsChecked == true) shortcut.SetResourceReference(BackgroundProperty, "Selected");
                else shortcut.ClearValue(BackgroundProperty);
            }
            radio.Checked += (_, _) => Highlight();
            radio.Unchecked += (_, _) => Highlight();
            Highlight();
            Commands.Children.Insert(slot++, shortcut);
        }
    }

    private bool applyToPin;
    private readonly Button toolsToggle = new();

    internal TextBlock AddToolbarGrip()
    {
        var grip = new TextBlock
        {
            Text = "\uE759", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 16, Padding = new Thickness(6, 8, 6, 8), Cursor = Cursors.SizeAll,
            Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
        };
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
        Workspace.SetResourceReference(Panel.BackgroundProperty, "Surface");
        Workspace.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Ink");
        var commands = (Border)Commands.Parent;
        Workspace.Children.Remove(commands);
        Workspace.Children.Insert(0, commands);
        DockPanel.SetDock(commands, Dock.Top);
        commands.HorizontalAlignment = HorizontalAlignment.Center;
        commands.Margin = commands.Padding = new Thickness(0);
        commands.BorderThickness = new Thickness(0);
        HeaderScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        ToolStripFrame.Margin = new Thickness(0, 4, 0, 0);
        ToolStripFrame.Padding = new Thickness(3);
        ToolStripFrame.CornerRadius = new CornerRadius(9);
        ToolStripFrame.BorderThickness = new Thickness(0);
        ToolStripFrame.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
        // The first row stays usable even when the drawing palette is folded.
        ToolSeparator.Visibility = Visibility.Collapsed;
        int slot = 1;
        foreach (var command in new[] { Undo, Redo, OptionsButton, ExportButton })
        {
            DrawingRow.Children.Remove(command);
            Commands.Children.Insert(slot++, command);
        }
        CommandIcon.StartGroup(Undo);
        CommandIcon.StartGroup(OptionsButton);
        AddInlinePalette();
        UpdateInlineOptions();
        CommandIcon.Describe(OptionsButton, Ui.Chinese ? "画笔样式" : "Drawing options");
        Options.IsVisibleChanged += (_, _) => UpdatePanelState(OptionsButton, Options);
        ExportOptions.IsVisibleChanged += (_, _) => UpdatePanelState(ExportButton, ExportOptions);
        Status.Margin = new Thickness(6, 0, 6, 4);
        Status.Text = "";
        Status.Style = new Style(typeof(TextBlock))
        {
            Triggers = { new Trigger { Property = TextBlock.TextProperty, Value = "",
                Setters = { new Setter(VisibilityProperty, Visibility.Collapsed) } } }
        };
        int index = 0;
        foreach (var tool in Enum.GetValues<MarkTool>())
        {
            var button = (RadioButton)Tools.Children[index++];
            button.Margin = new Thickness(tool is MarkTool.Pencil or MarkTool.Text or MarkTool.Redact or MarkTool.Select ? 6 : 1, 1, 1, 1);
            if (ToolHint(tool) is { Length: > 0 } hint) button.ToolTip = $"{button.ToolTip}\n{hint}";
        }
        toolsToggle.Click += (_, _) => ToggleInlineTools();
        Commands.Children.Insert(1, toolsToggle);
        UpdateToolsToggle();
        if (pin)
        {
            ExportButton.Visibility = Visibility.Collapsed;
            CommandIcon.Apply(PinCommand, "\uE73E", Ui.Chinese ? "应用到当前贴图 (Enter / Ctrl+T)" : "Apply to pin (Enter / Ctrl+T)");
            CopyCommand.ClearValue(StyleProperty);
            CopyCommand.BorderThickness = new Thickness(0);
            CopyCommand.Margin = new Thickness(1);
            CommandIcon.StartGroup(QuickSaveCommand);
            CommandIcon.MakePrimary(PinCommand);
            Commands.Children.Remove(PinCommand);
            Commands.Children.Add(PinCommand);
        }
        else
        {
            CommandIcon.Apply(CancelCommand, "\uE72B", Ui.Chinese ? "返回选区，放弃标注 (Esc)" : "Discard annotations and return (Esc)");
            CommandIcon.Apply(CopyCommand, "\uE73E", Ui.Chinese ? "完成并复制 (Enter)" : "Done and copy (Enter)");
            CommandIcon.MakePrimary(CopyCommand);
        }
        ArrangeInlineCommands(pin);
        IsEnabledChanged += (_, _) =>
        {
            Workspace.IsEnabled = IsEnabled;
            if (IsEnabled && !Accepted && surface.IsVisible) FocusDrawing();
        };
        return Workspace;
    }

    private static void UpdatePanelState(Button button, FrameworkElement panel)
    {
        if (panel.IsVisible || panel is ScrollViewer && panel.Visibility == Visibility.Visible)
            button.SetResourceReference(BackgroundProperty, "Selected");
        else
            button.ClearValue(BackgroundProperty);
    }

    private void UpdateToolsToggle()
    {
        bool expanded = HeaderScroll.Visibility == Visibility.Visible;
        CommandIcon.Apply(toolsToggle, expanded ? "\uE70E" : "\uE70D", expanded
            ? (Ui.Chinese ? "收起标注工具 (E)" : "Collapse tools (E)")
            : (Ui.Chinese ? "展开标注工具 (E)" : "Expand tools (E)"));
        UpdatePanelState(toolsToggle, HeaderScroll);
    }

    private void ToggleInlineTools()
    {
        commandGroups.Close();
        HeaderScroll.Visibility = HeaderScroll.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateToolsToggle();
        FocusDrawing();
    }

    internal void InlineKey(KeyEventArgs e)
    {
        if (!IsEnabled) { e.Handled = true; return; }
        if (e.Key == Key.Escape && commandGroups.Expanded)
        {
            commandGroups.Close();
            e.Handled = true;
            return;
        }
        if (ShortcutKeys.EventKey(e) == Key.E && Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is not TextBox &&
            pendingEffect == null && !surface.IsMouseCaptured)
        {
            e.Handled = true;
            if (!e.IsRepeat) ToggleInlineTools();
            return;
        }
        OnKey(this, e);
        if (e.Handled || e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None ||
            Keyboard.FocusedElement is TextBox or Button or ComboBox || surface.IsMouseCaptured) return;
        e.Handled = true;
        if (!e.IsRepeat) Finish(applyToPin ? CaptureAction.Pin : CaptureAction.Copy);
    }
}
