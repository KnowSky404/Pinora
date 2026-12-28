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
        if ((alpha == null || alpha == new CaptureToolbarPreferences()) && overrides == null)
            return ToolbarLayout.Default;
        var order = Legacy.Select(entry => entry.Id).ToList();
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

    // v1 only allowed the original 26 actions and grouped children by capability.
    // Never interpret a previously ignored pin/save/annotate entry as a new placement.
    internal static ToolbarLayout Upgrade(ToolbarLayout old)
    {
        var defaults = Legacy.Select(entry => entry.Id).ToArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string[] Existing(string csv) => csv.Split(',').Where(defaults.Contains).Where(seen.Add).ToArray();
        var primary = Existing(old.Primary);
        var secondary = Existing(old.Secondary);
        var groups = (old.Groups ?? "").Split(',').Where(ToolbarRegistry.Groups.Contains)
            .Concat(ToolbarRegistry.Groups).Distinct().ToArray();
        static int Segment(string id) => ToolbarRegistry.Get(id).Group switch
        {
            "edit" => 0, "drawing" => 2, _ => 1
        };
        var ordered = primary.Concat(defaults.Where(id => !seen.Contains(id))).OrderBy(Segment).ToArray();
        if (!old.SharedOrder && ordered.SequenceEqual(defaults) && groups.SequenceEqual(ToolbarRegistry.Groups))
            return ToolbarLayout.Default;
        // Keep old direct outputs ahead of the migrated actions. All new placements
        // will be resolved against the same ordered list across the four surfaces.
        string[] row = ["pin", "save", "annotate", .. ordered, .. groups];
        return new(string.Join(',', row),
            string.Join(',', secondary.Select(id => $"{ToolbarRegistry.Get(id).Group}/{id}")), Version: 2);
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
        // A malformed optional preference must not discard an otherwise valid custom order.
        // Sanitize only the view used for reading. SaveStyles preserves the original JSON.
        if (current.ValueKind == JsonValueKind.Object && current.EnumerateObject().Any(InvalidHidden))
        {
            var fields = new JsonObject();
            foreach (var item in current.EnumerateObject())
                if (!InvalidHidden(item)) fields[item.Name] = JsonNode.Parse(item.Value.GetRawText());
            current = JsonSerializer.SerializeToElement(fields);
        }
        static bool InvalidHidden(JsonProperty item) =>
            item.Name.Equals("hidden", StringComparison.OrdinalIgnoreCase) &&
            item.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null);

        var candidate = Section<ToolbarLayout>(current, options);
        bool valid = ToolbarLayout.Supported(candidate) &&
            current.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.Number &&
            version.TryGetInt32(out int number) && number == candidate!.Version &&
            (number == 1
                ? !current.EnumerateObject().Any(p => p.Name.Equals("groups", StringComparison.OrdinalIgnoreCase)
                    && p.Value.ValueKind == JsonValueKind.Null)
                : current.TryGetProperty("primary", out _) && current.TryGetProperty("secondary", out _));
        var layout = valid ? ToolbarLayout.Normalize(candidate) : Import(alpha, overrides);
        // New saves always include autoExpandTools. A user may deliberately
        // rebuild the old row and that choice must survive the next read.
        if (valid && candidate == ToolbarLayout.PreviousDefault &&
            !root.EnumerateObject().Any(p => p.Name.Equals("autoExpandTools", StringComparison.OrdinalIgnoreCase)))
            layout = ToolbarLayout.Default;
        var toolbar = alpha ?? new();
        // Keep the original record equality for an Alpha-only object, including after explicit Save.
        return preferences with
        {
            Toolbar = toolbar, ToolbarOverrides = overrides,
            ToolbarLayout = layout == Import(toolbar, null) ? null : layout
        };
    }
}
