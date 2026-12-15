using System;
using System.Collections.Generic;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    private readonly Dictionary<string, AnnotationPreset> styles;
    private readonly AnnotationPreset defaults;
    private bool initializedTool;

    private static bool HasStyle(MarkTool tool) => tool is not (MarkTool.Select or MarkTool.Eraser or MarkTool.Redact);

    private void RememberTool()
    {
        if (!initializedTool || !HasStyle(Tool)) return;
        var style = new AnnotationPreset(paletteOrder[ColorsList.SelectedIndex] - '0', (int)Math.Round(Stroke.Value),
            Pattern.SelectedIndex, int.Parse(((string)Angle.SelectedItem)[..^1]),
            (int)Math.Round(EffectSize.Value), EllipseMask.IsChecked == true, Series.SelectedIndex);
        if (style == DefaultFor(Tool))
            styles.Remove(Tool.ToString());
        else
            styles[Tool.ToString()] = style;
    }

    private AnnotationPreset DefaultFor(MarkTool tool) =>
        tool == MarkTool.Magnify ? defaults with { Size = Math.Min(defaults.Size, 8) } : defaults;

    private void RestoreTool(MarkTool tool)
    {
        initializedTool = true;
        var style = styles.GetValueOrDefault(tool.ToString(), DefaultFor(tool));
        ColorsList.SelectedIndex = paletteOrder.IndexOf((char)('0' + style.Color));
        Stroke.Value = style.Width;
        Pattern.SelectedIndex = style.Pattern;
        Angle.SelectedItem = $"{style.Angle}°";
        EffectSize.Value = Math.Min(EffectSize.Maximum, style.Size);
        EllipseMask.IsChecked = style.Ellipse;
        Series.SelectedIndex = style.Series;
    }

    internal Dictionary<string, AnnotationPreset> StyleSnapshot()
    {
        RememberTool();
        return new(styles);
    }
}
