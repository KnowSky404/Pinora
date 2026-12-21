namespace Pinora.Core;

public sealed record ToolbarGroup(string Id, IReadOnlyList<string> Children);

public sealed record ToolbarProjection(
    IReadOnlyList<string> Primary,
    IReadOnlyList<ToolbarGroup> Groups,
    IReadOnlyList<string> Fixed,
    IReadOnlyList<string> Rescue);

public sealed record ToolbarLayout(string Primary = "", string Secondary = "", string Groups = "",
    int Version = 1, bool SharedOrder = false)
{
    public const int MaxLength = 512;
    private static readonly string[] Defaults =
        ToolbarRegistry.Commands.Where(c => !c.Fixed).Select(c => c.Id).ToArray();

    public static ToolbarLayout Default { get; } =
        new(string.Join(',', Defaults), "", string.Join(',', ToolbarRegistry.Groups));

    private static string Segment(string id) => ToolbarRegistry.Get(id).Segment;
    private static string Group(string id) => ToolbarRegistry.Get(id).Group;
    private static string[] Split(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries);

    public static ToolbarLayout Normalize(ToolbarLayout? value)
    {
        if (value is not { Version: 1, Primary.Length: <= MaxLength,
                Secondary.Length: <= MaxLength, Groups.Length: <= MaxLength })
            return Default;

        var groups = Split(value.Groups).Where(ToolbarRegistry.Groups.Contains)
            .Concat(ToolbarRegistry.Groups).Distinct().ToArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // First occurrence wins, primary before secondary. Missing commands start on primary.
        string[] Known(string csv) => Split(csv).Where(ToolbarRegistry.Configurable).Where(seen.Add).ToArray();
        var primary = Known(value.Primary);
        var secondary = Known(value.Secondary);
        var completed = primary.Concat(Defaults.Where(id => !seen.Contains(id))).ToArray();
        var ordered = Defaults.Select(Segment).Distinct()
            .SelectMany(segment => completed.Where(id => Segment(id) == segment));
        var classified = groups.SelectMany(group => secondary.Where(id => Group(id) == group));
        bool sharedOrder = value.SharedOrder || !completed.Where(IsCommon).SequenceEqual(Defaults.Where(IsCommon));
        return new(string.Join(',', ordered), string.Join(',', classified), string.Join(',', groups),
            SharedOrder: sharedOrder);
    }

    private static bool IsCommon(string id) => Segment(id) == "common";

    public ToolbarLayout Toggle(string id)
    {
        var layout = Normalize(this);
        if (!ToolbarRegistry.Configurable(id)) return layout;
        var primary = Split(layout.Primary).ToList();
        var secondary = Split(layout.Secondary).ToList();
        if (primary.Remove(id)) secondary.Add(id);
        else
        {
            secondary.Remove(id);
            primary.Add(id);
        }
        // Stable partition in Normalize appends to the destination segment or semantic group.
        return Normalize(layout with { Primary = string.Join(',', primary), Secondary = string.Join(',', secondary) });
    }

    public ToolbarLayout Move(string id, int delta)
    {
        var layout = Normalize(this);
        return Split(layout.Primary).Contains(id)
            ? Normalize(layout with { Primary = Shift(layout.Primary, id, delta, Segment) })
            : layout with { Secondary = Shift(layout.Secondary, id, delta, Group) };
    }

    public ToolbarLayout MoveGroup(string group, int delta)
    {
        var layout = Normalize(this);
        return Normalize(layout with { Groups = Shift(layout.Groups, group, delta, _ => "") });
    }

    private static string Shift(string csv, string id, int delta, Func<string, string> partition)
    {
        var items = Split(csv);
        int index = Array.IndexOf(items, id);
        int target = index + delta;
        if (delta is not (-1 or 1) || index < 0 || target < 0 || target >= items.Length ||
            partition(items[target]) != partition(id)) return csv;
        (items[index], items[target]) = (items[target], items[index]);
        return string.Join(',', items);
    }

    public ToolbarProjection Project(ToolbarSurface surface, bool compact = false,
        bool history = true, bool magnifier = true)
    {
        var layout = Normalize(this);
        bool Available(string id) => ToolbarRegistry.Get(id).Supports(surface) &&
            (history || id != "history") && (magnifier || id != "magnifier");

        var anchors = ToolbarRegistry.Commands.Where(c => c.Fixed && Available(c.Id))
            .Select(c => c.Id).ToArray();
        if (surface == ToolbarSurface.Editor)
            anchors = anchors.OrderByDescending(id => id == "output-options").ToArray();

        var primary = Split(layout.Primary).Where(Available).ToArray();
        var secondary = Split(layout.Secondary).Where(Available).ToArray();
        // Alpha used different orders on capture and annotation. Keep those defaults until
        // the user edits the common segment, then honor the same order on every surface.
        if (!layout.SharedOrder && surface != ToolbarSurface.Capture)
        {
            string[] common = ["ocr", "upload", "scan", "quick-save"];
            primary = primary.Where(id => Segment(id) == "edit")
                .Concat(common.Where(Available))
                .Concat(primary.Where(id => Segment(id) == "drawing")).ToArray();
        }

        if (compact && surface == ToolbarSurface.Capture)
            return new(primary.Take(1).ToArray(), [], anchors, primary.Skip(1).Concat(secondary).ToArray());

        // Secondary is already classified and ordered. For the compact annotation launcher
        // keep consecutive category runs rather than regrouping non-adjacent primary items.
        string[] menu = compact ? [.. primary, .. secondary] : secondary;
        var groups = new List<ToolbarGroup>();
        int start = 0;
        while (start < menu.Length)
        {
            string group = Group(menu[start]);
            int end = start + 1;
            while (end < menu.Length && Group(menu[end]) == group) end++;
            groups.Add(new(group, menu[start..end]));
            start = end;
        }
        return new(compact ? [] : primary, groups, anchors, []);
    }
}
