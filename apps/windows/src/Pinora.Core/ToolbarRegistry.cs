using System.Collections.Frozen;

namespace Pinora.Core;

[Flags]
public enum ToolbarSurface
{
    Capture = 1,
    Inline = 2,
    Pin = 4,
    Editor = 8
}

public sealed record ToolbarCommand(string Id, string Group, ToolbarSurface Surfaces, bool Fixed = false)
{
    // Primary reordering stops at the edge of each panel. Secondary reordering uses Group.
    public string Segment => Fixed ? "fixed" : Group is "edit" or "drawing" ? Group : "common";

    public bool Supports(ToolbarSurface surface) => (Surfaces & surface) != 0;
}

public static class ToolbarRegistry
{
    private const ToolbarSurface Capture = ToolbarSurface.Capture;
    private const ToolbarSurface Inline = ToolbarSurface.Inline;
    private const ToolbarSurface Pin = ToolbarSurface.Pin;
    private const ToolbarSurface Editor = ToolbarSurface.Editor;
    private const ToolbarSurface Annotation = Inline | Pin | Editor;
    private const ToolbarSurface All = Capture | Annotation;

    public static IReadOnlyList<string> Groups { get; } =
        Array.AsReadOnly<string>(["read", "file", "region", "edit", "drawing", "more"]);

    // Registry order is the default order within each primary segment.
    public static IReadOnlyList<ToolbarCommand> Commands { get; } = Array.AsReadOnly<ToolbarCommand>(
    [
        new("undo", "edit", Annotation),
        new("redo", "edit", Annotation),
        new("options", "edit", Annotation),
        new("ocr", "read", All),
        new("quick-save", "file", All),
        new("scan", "read", All),
        new("scroll", "region", Capture),
        new("upload", "file", All),
        new("size", "region", Capture),
        new("history", "more", Capture),
        new("arrow", "drawing", Annotation),
        new("rectangle", "drawing", Annotation),
        new("ellipse", "drawing", Annotation),
        new("line", "drawing", Annotation),
        new("pencil", "drawing", Annotation),
        new("highlight", "drawing", Annotation),
        new("text", "drawing", Annotation),
        new("number", "drawing", Annotation),
        new("redact", "drawing", Annotation),
        new("eraser", "drawing", Annotation),
        new("mosaic", "drawing", Annotation),
        new("blur", "drawing", Annotation),
        new("magnify", "drawing", Annotation),
        new("area-brush", "drawing", Annotation),
        new("select", "drawing", Annotation),
        new("polyline", "drawing", Annotation),

        new("cancel", "edit", Annotation, true),
        new("tools-toggle", "edit", Inline | Pin, true),
        new("output-options", "file", Inline | Editor, true),
        new("pin", "file", Capture | Inline | Editor, true),
        new("save", "file", All, true),
        new("copy", "file", All, true),
        new("annotate", "edit", Capture, true),
        new("magnifier", "region", Capture, true),
        new("apply-to-pin", "edit", Pin, true)
    ]);

    private static readonly FrozenDictionary<string, ToolbarCommand> ById =
        Commands.ToFrozenDictionary(command => command.Id, StringComparer.Ordinal);

    public static ToolbarCommand Get(string id) => ById[id];

    public static string DrawingName(string id)
    {
        if (Get(id).Group != "drawing") throw new ArgumentException("Expected a drawing tool.", nameof(id));
        return id == "area-brush" ? "AreaBrush" : char.ToUpperInvariant(id[0]) + id[1..];
    }

    internal static bool Configurable(string id) =>
        ById.TryGetValue(id, out var command) && !command.Fixed;
}
