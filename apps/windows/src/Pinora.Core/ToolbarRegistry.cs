using System.Collections.Frozen;

namespace Pinora.Core;

public sealed record ToolbarCommand(string Id, string Group, bool Fixed = false)
{
    // Tool identity stays independent of the user-selected menu.
    public bool IsDrawing => Group == "drawing" && Id != "annotate";
}

public static class ToolbarRegistry
{
    public static IReadOnlyList<string> Groups { get; } =
        Array.AsReadOnly<string>(["read", "file", "region", "edit", "drawing", "more"]);

    // The first 26 IDs are also the historical v1 fallback order.
    public static IReadOnlyList<ToolbarCommand> Commands { get; } = Array.AsReadOnly<ToolbarCommand>(
    [
        new("undo", "edit"),
        new("redo", "edit"),
        new("options", "edit"),
        new("ocr", "read"),
        new("quick-save", "file"),
        new("scan", "read"),
        new("scroll", "region"),
        new("upload", "file"),
        new("size", "region"),
        new("history", "more"),
        new("arrow", "drawing"),
        new("rectangle", "drawing"),
        new("ellipse", "drawing"),
        new("line", "drawing"),
        new("pencil", "drawing"),
        new("highlight", "drawing"),
        new("text", "drawing"),
        new("number", "drawing"),
        new("redact", "drawing"),
        new("eraser", "drawing"),
        new("mosaic", "drawing"),
        new("blur", "drawing"),
        new("magnify", "drawing"),
        new("area-brush", "drawing"),
        new("select", "drawing"),
        new("polyline", "drawing"),

        new("cancel", "edit", true),
        new("tools-toggle", "edit", true),
        new("output-options", "file", true),
        new("pin", "file"),
        new("save", "file"),
        new("copy", "file", true),
        new("annotate", "drawing"),
        new("magnifier", "region", true)
    ]);

    private static readonly FrozenDictionary<string, ToolbarCommand> ById =
        Commands.ToFrozenDictionary(command => command.Id, StringComparer.Ordinal);

    public static ToolbarCommand Get(string id) => ById[id];

    public static string DrawingName(string id)
    {
        if (!Get(id).IsDrawing) throw new ArgumentException("Expected a drawing tool.", nameof(id));
        return id == "area-brush" ? "AreaBrush" : char.ToUpperInvariant(id[0]) + id[1..];
    }

    // Position locks are independent of visibility. Always keep an exit and a completion action.
    public static bool CanHide(string id) =>
        Groups.Contains(id) || id is not ("cancel" or "copy") && ById.ContainsKey(id);

    internal static bool Configurable(string id) =>
        ById.TryGetValue(id, out var command) && !command.Fixed;
}
