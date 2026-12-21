using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Pinora.Core;

internal static class CaptureToolbarMigration
{
    // PRE.12 stored a set of inversions, not an ordered list. Never infer IDs from enum ordinals.
    private static readonly (string Old, string Id, bool Primary)[] Legacy =
    [
        ("Undo", "undo", true), ("Redo", "redo", true), ("Style", "options", true),
        ("Ocr", "ocr", false), ("QuickSave", "quick-save", false), ("Scan", "scan", false),
        ("Scroll", "scroll", true), ("Upload", "upload", false), ("Size", "size", false),
        ("History", "history", false), ("Arrow", "arrow", false), ("Rectangle", "rectangle", false),
        ("Ellipse", "ellipse", false), ("Line", "line", false), ("Pencil", "pencil", false),
        ("Highlight", "highlight", false), ("Text", "text", false), ("Number", "number", false),
        ("Redact", "redact", false), ("Eraser", "eraser", false), ("Mosaic", "mosaic", false),
        ("Blur", "blur", false), ("Magnify", "magnify", false), ("AreaBrush", "area-brush", false),
        ("Select", "select", false), ("Polyline", "polyline", false)
    ];

    public static ToolbarLayout Import(CaptureToolbarPreferences? alpha, string? overrides)
    {
        var order = ToolbarLayout.Default.Primary.Split(',').ToList();
        HashSet<string> secondary = [];
        if (overrides != null)
        {
            var inverted = overrides.Split(',').ToHashSet(StringComparer.Ordinal);
            foreach (var (old, id, primary) in Legacy)
                if (primary == inverted.Contains(old)) secondary.Add(id);
        }
        if (alpha != null)
        {
            var ids = alpha.OrderedActions();
            int start = ids.Min(id => order.IndexOf(id));
            order.RemoveAll(ids.Contains);
            order.InsertRange(start, ids);
            secondary.ExceptWith(ids);
            secondary.UnionWith(ids.Where(alpha.IsOverflowOnly));
        }
        return ToolbarLayout.Normalize(new(string.Join(',', order.Where(id => !secondary.Contains(id))),
            string.Join(',', order.Where(secondary.Contains))));
    }

    private static T? Section<T>(JsonElement section, JsonSerializerOptions options) where T : class
    {
        if (section.ValueKind != JsonValueKind.Object) return null;
        try { return section.Deserialize<T>(options); }
        catch (JsonException) when (options.UnmappedMemberHandling == JsonUnmappedMemberHandling.Skip)
        {
            return null;
        }
    }

    internal static string? Overrides(string? csv)
    {
        if (csv is not { Length: > 0 and <= 512 })
            return null;
        var ids = csv.Split(',').Where(id => Legacy.Any(entry => entry.Old == id)).Distinct().ToArray();
        return ids.Length > 0 ? string.Join(',', ids) : null;
    }

    public static CapturePreferences Read(JsonElement root, JsonSerializerOptions options)
    {
        // Separate toolbar data before applying the existing validation to all other settings.
        JsonElement old = default, pre = default, current = default;
        var data = new JsonObject();
        foreach (var field in root.EnumerateObject())
        {
            if (field.Name.Equals("toolbar", StringComparison.OrdinalIgnoreCase)) old = field.Value;
            else if (field.Name.Equals("toolbarOverrides", StringComparison.OrdinalIgnoreCase)) pre = field.Value;
            else if (field.Name.Equals("toolbarLayout", StringComparison.OrdinalIgnoreCase)) current = field.Value;
            else data[field.Name] = JsonNode.Parse(field.Value.GetRawText());
        }

        var preferences = data.Deserialize<CapturePreferences>(options)!;
        var alpha = Section<CaptureToolbarPreferences>(old, options);
        if (alpha != null) alpha = CaptureToolbarPreferences.Normalize(alpha);
        var overrides = pre.ValueKind == JsonValueKind.String ? Overrides(pre.GetString()) : null;
        var candidate = Section<ToolbarLayout>(current, options);
        bool valid = candidate is { Version: 1, Primary.Length: <= ToolbarLayout.MaxLength,
            Secondary.Length: <= ToolbarLayout.MaxLength, Groups.Length: <= ToolbarLayout.MaxLength } &&
            current.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.Number &&
            version.TryGetInt32(out int number) && number == 1;
        var layout = valid ? ToolbarLayout.Normalize(candidate) : Import(alpha, overrides);
        var toolbar = alpha ?? new();
        // Keep the original record equality for an Alpha-only object, including after explicit Save.
        return preferences with
        {
            Toolbar = toolbar, ToolbarOverrides = overrides,
            ToolbarLayout = layout == Import(toolbar, null) ? null : layout
        };
    }
}
