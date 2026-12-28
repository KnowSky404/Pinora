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
    // Tool identity stays independent of the user-selected menu.
    public bool IsDrawing => Group == "drawing" && Id != "annotate";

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

    // The first 26 IDs are also the historical v1 fallback order.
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
        new("arrow", "drawing", All),
        new("rectangle", "drawing", All),
        new("ellipse", "drawing", All),
        new("line", "drawing", All),
        new("pencil", "drawing", All),
        new("highlight", "drawing", All),
        new("text", "drawing", All),
        new("number", "drawing", All),
        new("redact", "drawing", All),
        new("eraser", "drawing", All),
        new("mosaic", "drawing", All),
        new("blur", "drawing", All),
        new("magnify", "drawing", All),
        new("area-brush", "drawing", All),
        new("select", "drawing", All),
        new("polyline", "drawing", All),

        new("cancel", "edit", Annotation, true),
        new("tools-toggle", "edit", Inline | Pin, true),
        new("output-options", "file", Inline | Editor, true),
        new("pin", "file", Capture | Inline | Editor),
        new("save", "file", All),
        new("copy", "file", All, true),
        new("annotate", "drawing", Capture),
        new("magnifier", "region", Capture, true),
        new("apply-to-pin", "edit", Pin, true)
    ]);

    private static readonly FrozenDictionary<string, ToolbarCommand> ById =
        Commands.ToFrozenDictionary(command => command.Id, StringComparer.Ordinal);

    public static ToolbarCommand Get(string id) => ById[id];

    public static string DrawingName(string id)
    {
        if (!Get(id).IsDrawing) throw new ArgumentException("Expected a drawing tool.", nameof(id));
        return id == "area-brush" ? "AreaBrush" : char.ToUpperInvariant(id[0]) + id[1..];
    }

    internal static bool Configurable(string id) =>
        ById.TryGetValue(id, out var command) && !command.Fixed;
}
