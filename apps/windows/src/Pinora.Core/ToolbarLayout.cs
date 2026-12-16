namespace Pinora.Core;

public static class ToolbarLayout
{
    public static bool Drawing(string id) => AnnotationPreset.KnownTool(id) || id is "Select" or "Redact" or "Eraser";

    public static bool Known(string id) => Drawing(id) || id is "Edit" or "Copy" or "Save" or "QuickSave"
        or "Ocr" or "Scan" or "Scroll" or "Pin" or "Upload" or "Size" or "Loupe" or "History"
        or "Done" or "Back" or "Undo" or "Redo" or "Style" or "Export";

    public static bool DefaultPrimary(string id) => !Drawing(id) && id is not
        ("Ocr" or "Scan" or "QuickSave" or "Save" or "Upload" or "Size" or "Loupe" or "History");

    public static bool Primary(string id, string? overrides) =>
        DefaultPrimary(id) != (overrides?.Split(',').Contains(id, StringComparer.Ordinal) == true);
}
