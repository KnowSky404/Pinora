using System;
using System.Windows.Media;

namespace Pinora.App.Presentation;

// All paths share a 20 × 20 viewport and inherit the selected tool's foreground.
internal static class ToolIcons
{
    internal static Geometry For(MarkTool tool)
    {
        var geometry = Geometry.Parse(tool switch
        {
            MarkTool.Select => "M3,2 L17,10 L11,11 L15,17 L12,19 L8,12 L4,17 Z",
            MarkTool.Arrow => "M3,17 L17,3 M7,3 H17 V13",
            MarkTool.Rectangle => "M2,4 H18 V16 H2 Z",
            MarkTool.Ellipse => "M2,10 A8,6 0 1 1 18,10 A8,6 0 1 1 2,10",
            MarkTool.Polyline => "M2,16 L7,5 L12,14 L18,3",
            MarkTool.Line => "M3,17 L17,3",
            MarkTool.Pencil => "M3,13 L14,2 L18,6 L7,17 L2,18 Z M11,5 L15,9",
            MarkTool.Highlight => "M14,2 L5,11 L9,15 L18,6 M6,12 L3,15 L5,17 L8,14 M2,18 H16",
            MarkTool.Text => "M3,6 V3 H17 V6 M10,3 V17 M6,17 H14",
            MarkTool.Number => "M7,3 L5,17 M15,3 L13,17 M3,7 H18 M2,13 H17",
            MarkTool.Redact => "M2,5 H18 V15 H2 Z M5,8 H15 M5,10 H15 M5,12 H15",
            MarkTool.Eraser => "M2,12 L12,2 L18,8 L9,17 H7 Z M6,8 L12,14 M9,17 H18",
            MarkTool.Mosaic => "M2,2 H8 V8 H2 Z M12,2 H18 V8 H12 Z M2,12 H8 V18 H2 Z M12,12 H18 V18 H12 Z",
            MarkTool.Blur => "M10,2 C8,5 4,9 4,12 A6,6 0 0 0 16,12 C16,9 12,5 10,2 Z M7,12 Q7,14 9,15",
            MarkTool.Magnify => "M2,8 A6,6 0 1 1 14,8 A6,6 0 1 1 2,8 M12.5,12.5 L18,18 M5,8 H11 M8,5 V11",
            MarkTool.AreaBrush => "M2,11 L10,3 L17,10 L9,18 Z M4,2 L10,8 M3,11 H16 M17,14 L16,17 H18 Z",
            _ => throw new ArgumentOutOfRangeException(nameof(tool))
        });
        geometry.Freeze();
        return geometry;
    }
}
