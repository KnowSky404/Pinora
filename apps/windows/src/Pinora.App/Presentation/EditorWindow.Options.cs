using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    private readonly bool autoExpandTools;

    private void InitializeOptions()
    {
        toolsToggle.Click += (_, _) => ToggleToolDetails();
        Options.IsVisibleChanged += (_, _) => UpdatePanelState(OptionsButton, Options);
        ExportOptions.IsVisibleChanged += (_, _) => UpdatePanelState(ExportButton, ExportOptions);
        Stroke.ValueChanged += (_, _) => UpdateWidth(Tool, false);
        EditWidth.ValueChanged += (_, _) =>
        {
            if (surface.Selected is { } mark) UpdateWidth(mark.Tool, true);
        };
        FontPixels.SelectionChanged += (_, _) => SetFontWidth(FontPixels, Stroke);
        EditFontPixels.SelectionChanged += (_, _) => SetFontWidth(EditFontPixels, EditWidth);
        EffectSize.ValueChanged += (_, _) => UpdateEffectSize(Tool, EffectSize, EffectValue);
        EditEffectSize.ValueChanged += (_, _) =>
        {
            if (surface.Selected is { } mark) UpdateEffectSize(mark.Tool, EditEffectSize, EditEffectValue);
        };
    }

    private static Visibility ShowWhen(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void ConfigureDrawingOptions()
    {
        bool styled = HasStyle(Tool);
        bool effect = Tool is MarkTool.Blur or MarkTool.Mosaic or MarkTool.Magnify;
        bool ink = styled && !effect;
        OptionsButton.IsEnabled = !inline || styled;
        if (inline)
        {
            string title = Ui.Chinese ? "工具属性" : "Tool properties";
            CommandIcon.DescribeAction(OptionsButton, title, styled ? title :
                Ui.Chinese ? "当前工具没有可调属性" : "This tool has no adjustable properties");
        }
        DrawingOptions.Visibility = ShowWhen(styled);
        ColorsList.Visibility = ShowWhen(ink && !inline);
        swatches.Visibility = ShowWhen(ink && inline);
        ColorsList.IsEnabled = UseCustomColor.IsEnabled = ink;
        UseCustomColor.Visibility = Angle.Visibility = ShowWhen(ink);
        UpdateCustomColorVisibility();
        Series.Visibility = ShowWhen(Tool == MarkTool.Number);
        EffectOptions.Visibility = ShowWhen(effect);
        if (effect) ConfigureEffect(Tool, EffectSize, EffectLabel, EffectValue);
        ConfigureWidth(Tool, false);
    }

    private void ConfigureWidth(MarkTool tool, bool editing)
    {
        bool pattern = tool is MarkTool.Line or MarkTool.Arrow or MarkTool.Rectangle or MarkTool.Ellipse or
            MarkTool.Polyline or MarkTool.Pencil;
        bool font = tool is MarkTool.Text or MarkTool.Number;
        bool line = pattern || tool == MarkTool.Highlight;
        var width = editing ? EditWidth : Stroke;
        var picker = editing ? EditFontPixels : FontPixels;
        var label = editing ? EditWidthLabel : WidthLabel;
        (editing ? EditPattern : Pattern).Visibility = ShowWhen(pattern);
        (editing ? EditWidthPanel : WidthPanel).Visibility = ShowWhen(font || line);
        (editing ? EditWidthValue : WidthValue).Visibility = width.Visibility = ShowWhen(line);
        picker.Visibility = ShowWhen(font);
        label.Text = tool switch
        {
            MarkTool.Text => Ui.Chinese ? "字号" : "Font size",
            MarkTool.Number => Ui.Chinese ? "编号大小" : "Number size",
            _ => Ui.StrokeWidth
        };
        AutomationProperties.SetName(width, label.Text);
        if (font)
        {
            AutomationProperties.SetName(picker, label.Text);
            // Text and number presets share some displayed sizes at different
            // levels. Do not carry a matching display string across tools.
            picker.SelectedIndex = -1;
            picker.ItemsSource = Enumerable.Range(1, 16).Select(level =>
                $"{(tool == MarkTool.Text ? AnnotationLayer.TextSize(level) : AnnotationLayer.NumberSize(level))} px").ToArray();
        }
        UpdateWidth(tool, editing);
    }

    // Presets store a level from 1 to 16. The font controls display the actual
    // size used by the renderer, without changing stored styles or undo data.
    private static void SetFontWidth(ComboBox picker, Slider width)
    {
        if (picker.SelectedIndex >= 0) width.Value = picker.SelectedIndex + 1;
    }

    private void UpdateWidth(MarkTool tool, bool editing)
    {
        var width = editing ? EditWidth : Stroke;
        if (tool is MarkTool.Text or MarkTool.Number)
        {
            (editing ? EditFontPixels : FontPixels).SelectedIndex = (int)width.Value - 1;
            return;
        }
        double size = tool == MarkTool.Highlight ? AnnotationLayer.HighlightSize(width.Value) : width.Value;
        (editing ? EditWidthValue : WidthValue).Text = $"{size:0} px";
    }

    private static void ConfigureEffect(MarkTool tool, Slider slider, TextBlock label, TextBlock value)
    {
        label.Text = tool switch
        {
            MarkTool.Magnify => Ui.Chinese ? "倍率" : "Zoom",
            MarkTool.Blur => Ui.Chinese ? "模糊半径" : "Blur radius",
            _ => Ui.Chinese ? "色块大小" : "Block size"
        };
        AutomationProperties.SetName(slider, label.Text);
        slider.ToolTip = tool == MarkTool.Magnify ? Ui.Magnification : Ui.SizeInPixels;
        UpdateEffectSize(tool, slider, value);
    }

    private static void UpdateEffectSize(MarkTool tool, Slider slider, TextBlock value) =>
        value.Text = tool == MarkTool.Magnify ? $"{slider.Value:0}×" : $"{slider.Value:0} px";

    private void ToggleOptions(object sender, RoutedEventArgs e) =>
        ShowDetails(Options.Visibility != Visibility.Visible);

    private void ToggleExport(object sender, RoutedEventArgs e) =>
        ShowDetails(ExportOptions.Visibility != Visibility.Visible, export: true);

    private void ToggleToolDetails()
    {
        ShowDetails(HeaderScroll.Visibility != Visibility.Visible);
        FocusDrawing();
    }

    private void ReopenToolOptions()
    {
        if (autoExpandTools) ShowDetails(HasStyle(Tool) || Tool == MarkTool.Select);
    }

    private void ShowDetails(bool expanded, bool export = false)
    {
        HeaderScroll.Visibility = ShowWhen(expanded);
        ExportOptions.Visibility = ShowWhen(expanded && export);
        bool properties = expanded && !export;
        SelectionSlot.Visibility = ShowWhen(properties && Tool == MarkTool.Select);
        Options.Visibility = ShowWhen(properties && (!inline || HasStyle(Tool)));
        UpdateActiveHint();
        UpdateToolsToggle();
        if (expanded) HeaderScroll.ScrollToTop();
    }
}
