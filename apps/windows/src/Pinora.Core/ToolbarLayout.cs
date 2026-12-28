using System.Text.Json.Serialization;

namespace Pinora.Core;

public sealed record ToolbarGroup(string Id, IReadOnlyList<string> Children);

public sealed record ToolbarProjection(
    IReadOnlyList<string> Row,
    IReadOnlyList<string> Primary,
    IReadOnlyList<ToolbarGroup> Groups,
    IReadOnlyList<string> Fixed);

// v1 used Groups and SharedOrder to sequence separate panels. In v2 Primary interleaves
// command and menu IDs. Secondary stores ordered menu/command pairs, never nested menus.
public sealed record ToolbarLayout(string Primary = "", string Secondary = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Groups = null,
    int Version = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SharedOrder = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Hidden = null)
{
    public const int MaxLength = 512;
    public static ToolbarLayout Default { get; } = new(
        "undo,redo,arrow,rectangle,drawing,text,number,mosaic,edit,read,file,pin,more,region",
        "drawing/ellipse,drawing/line,drawing/polyline,drawing/pencil,drawing/highlight," +
        "drawing/area-brush,drawing/select,drawing/eraser,drawing/annotate," +
        "edit/redact,edit/blur,edit/magnify,read/ocr,read/scan,file/save,file/quick-save,file/upload," +
        "more/options,more/size,more/scroll,more/history", Version: 2);

    // Upgrade only the exact previous preset on disk, never a user's in-progress edits.
    internal static ToolbarLayout PreviousDefault { get; } = new(
        "pin,undo,redo,drawing,text,number,options,edit,read,file,region,more",
        "drawing/annotate,drawing/arrow,drawing/rectangle,drawing/ellipse,drawing/line,drawing/polyline," +
        "drawing/pencil,drawing/highlight,drawing/area-brush,drawing/select,drawing/eraser," +
        "edit/redact,edit/mosaic,edit/blur,edit/magnify,read/ocr,read/scan," +
        "file/save,file/quick-save,file/upload,region/size,region/scroll,more/history", Version: 2);

    private static string[] Split(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries);
    private static bool Menu(string id) => ToolbarRegistry.Groups.Contains(id);

    internal static bool Supported(ToolbarLayout? layout) =>
        layout is { Primary.Length: <= MaxLength, Secondary.Length: <= MaxLength } &&
        layout.Groups is not { Length: > MaxLength } && layout.Version is 1 or 2;

    public static ToolbarLayout Normalize(ToolbarLayout? value)
    {
        if (!Supported(value)) return Default;
        var layout = value!.Version == 1 ? CaptureToolbarMigration.Upgrade(value) : value;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<string> row = [];
        var children = ToolbarRegistry.Groups.ToDictionary(id => id, _ => new List<string>());
        void Include(ToolbarLayout source)
        {
            foreach (string id in Split(source.Primary))
                if ((Menu(id) || ToolbarRegistry.Configurable(id)) && seen.Add(id)) row.Add(id);
            foreach (string pair in Split(source.Secondary))
            {
                int slash = pair.IndexOf('/');
                if (slash <= 0 || !children.TryGetValue(pair[..slash], out var menu)) continue;
                string id = pair[(slash + 1)..];
                if (ToolbarRegistry.Configurable(id) && seen.Add(id)) menu.Add(id);
            }
        }

        // Explicit placements win. Fill holes from defaults, including dormant empty menus.
        Include(layout);
        Include(Default);
        var secondary = row.Where(Menu).SelectMany(group => children[group].Select(id => $"{group}/{id}"));
        return new(string.Join(',', row), string.Join(',', secondary), Version: 2,
            Hidden: NormalizeHidden(layout.Hidden));
    }

    // Canonical ordering keeps draft equality independent of the order of toggles.
    private static string? NormalizeHidden(string? ids)
    {
        if (ids is not { Length: > 0 and <= MaxLength }) return null;
        var hidden = string.Join(',', Split(ids).Where(ToolbarRegistry.CanHide).Distinct().Order(StringComparer.Ordinal));
        return hidden.Length == 0 ? null : hidden;
    }

    public bool IsHidden(string id) => Hidden != null && Split(Hidden).Contains(id);

    public ToolbarLayout SetHidden(string id, bool hidden)
    {
        var layout = Normalize(this);
        if (!ToolbarRegistry.CanHide(id) || hidden == layout.IsHidden(id)) return layout;
        var ids = Split(layout.Hidden ?? "");
        return layout with { Hidden = NormalizeHidden(string.Join(',', hidden ? ids.Append(id) : ids.Where(key => key != id))) };
    }

    private IEnumerable<(string Group, string Id)> Pairs()
    {
        foreach (string pair in Split(Secondary))
        {
            int slash = pair.IndexOf('/');
            yield return (pair[..slash], pair[(slash + 1)..]);
        }
    }

    public string GroupOf(string id) =>
        Normalize(this).Pairs().FirstOrDefault(pair => pair.Id == id).Group ?? ToolbarRegistry.Get(id).Group;

    public ToolbarLayout Place(string id, string? group)
    {
        var layout = Normalize(this);
        if (!ToolbarRegistry.Configurable(id) || group != null && !Menu(group)) return layout;
        var row = Split(layout.Primary).ToList();
        var items = layout.Pairs().ToList();
        if (group == null ? row.Contains(id) : items.Contains((group, id))) return layout;
        row.Remove(id);
        items.RemoveAll(item => item.Id == id);
        if (group == null) row.Add(id);
        else items.Add((group, id));
        return Normalize(layout with
        {
            Primary = string.Join(',', row),
            Secondary = string.Join(',', items.Select(pair => $"{pair.Group}/{pair.Id}"))
        });
    }

    // Swap peers without changing group membership.
    public ToolbarLayout Swap(string id, string other)
    {
        var layout = Normalize(this);
        var row = Split(layout.Primary);
        int a = Array.IndexOf(row, id), b = Array.IndexOf(row, other);
        if (a >= 0 && b >= 0)
        {
            (row[a], row[b]) = (row[b], row[a]);
            return Normalize(layout with { Primary = string.Join(',', row) });
        }
        var pairs = layout.Pairs().ToArray();
        a = Array.FindIndex(pairs, item => item.Id == id);
        b = Array.FindIndex(pairs, item => item.Id == other);
        if (a < 0 || b < 0 || pairs[a].Group != pairs[b].Group) return layout;
        (pairs[a], pairs[b]) = (pairs[b], pairs[a]);
        return layout with { Secondary = string.Join(',', pairs.Select(pair => $"{pair.Group}/{pair.Id}")) };
    }

    // The host may disable a command, but it never changes the user's positions.
    public ToolbarProjection Project(bool compact = false, bool includeHidden = false)
    {
        var layout = Normalize(this);
        // Filter after normalization so missing placements and deliberately hidden ones stay distinct.
        var hidden = Split(layout.Hidden ?? "").ToHashSet(StringComparer.Ordinal);
        bool Show(string id) => includeHidden || !hidden.Contains(id);
        var children = layout.Pairs().Where(pair => Show(pair.Id)).ToLookup(pair => pair.Group, pair => pair.Id);
        List<string> row = [], primary = [], anchors = [];
        List<ToolbarGroup> groups = [];
        void Anchor(string id)
        {
            if (!Show(id)) return;
            row.Add(id);
            anchors.Add(id);
        }

        Anchor("cancel");
        Anchor("tools-toggle");
        foreach (string id in Split(layout.Primary))
        {
            if (!Show(id)) continue;
            if (Menu(id))
            {
                if (!children.Contains(id) && !(includeHidden && hidden.Contains(id))) continue;
                groups.Add(new(id, children[id].ToArray()));
            }
            else
            {
                if (compact) groups.Add(new(ToolbarRegistry.Get(id).Group, [id]));
                else primary.Add(id);
            }
            if (!compact) row.Add(id);
        }
        if (compact && groups.Count != 0) row.Add("rescue");
        Anchor("magnifier");
        Anchor("output-options");
        Anchor("copy");

        return new(row, primary, groups, anchors);
    }
}
