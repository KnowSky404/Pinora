namespace Pinora.Core;

// Only bounded appearance values belong here. Never store annotation text, geometry or pixels.
public sealed record AnnotationPreset(int Color = 0, int Width = 3, int Pattern = 0,
    int Angle = 0, int Size = 12, bool Ellipse = false, int Series = 0)
{
    internal bool Valid => Color is >= 0 and <= 5 && Width is >= 1 and <= 16 &&
        Pattern is >= 0 and <= 2 && Angle is 0 or 15 or 30 or 45 or 90 or 180 or 270 or 315 or 330 or 345 &&
        Size is >= 2 and <= 128 && Series is >= 0 and <= 3;

    internal static bool KnownTool(string name) => name is "Arrow" or "Rectangle" or "Ellipse" or "Line"
        or "Pencil" or "Highlight" or "Text" or "Number" or "Mosaic" or "Blur" or "Magnify" or "AreaBrush" or "Polyline";
}
