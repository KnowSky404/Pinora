using System.Text.Json.Serialization;

namespace Pinora.Core;

public sealed record CaptureToolbarPreferences(string Order = "", string OverflowOnly = "")
{
    private static readonly string[] Known = ["quick-save", "scan", "scroll", "upload", "size", "history"];

    [JsonIgnore]
    public bool Valid => ValidIds(Order) && ValidIds(OverflowOnly);

    internal static CaptureToolbarPreferences Normalize(CaptureToolbarPreferences? layout) =>
        new(NormalizeIds(layout?.Order), NormalizeIds(layout?.OverflowOnly));

    private static string NormalizeIds(string? value) =>
        value is null || value.Length > 96 ? "" : string.Join(",",
            Split(value).Where(id => Known.Contains(id, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal));

    public IReadOnlyList<string> OrderedActions()
    {
        EnsureValid();
        return Split(Order).Concat(Known).Distinct(StringComparer.Ordinal).ToArray();
    }

    public bool IsOverflowOnly(string action)
    {
        EnsureValid();
        return Split(OverflowOnly).Contains(action, StringComparer.Ordinal);
    }

    private void EnsureValid()
    {
        if (!Valid) throw new InvalidDataException("Invalid capture toolbar layout.");
    }

    private static bool ValidIds(string? value)
    {
        if (value is null || value.Length > 96) return false;
        var items = Split(value);
        return items.All(id => Known.Contains(id, StringComparer.Ordinal)) &&
            items.Distinct(StringComparer.Ordinal).Count() == items.Length;
    }

    private static string[] Split(string value) => value.Length == 0 ? [] : value.Split(',');
}
