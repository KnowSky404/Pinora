using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media.Imaging;

namespace Pinora.App.Workflows;

internal sealed record RecentImage(BitmapSource Image, DateTime Created)
{
    public long Pixels => (long)Image.PixelWidth * Image.PixelHeight;
    public string Output { get; init; } = Ui.Chinese ? "已载入" : "Loaded";
    public string Dimensions => $"{Image.PixelWidth} × {Image.PixelHeight}";
    public string Timestamp => Created.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    public string Name { get; init; } = "";
    public bool Starred { get; init; }
    public string Caption => (Starred ? "★ " : "") + (Name.Length == 0 ? Output : Name + " · " + Output);
    public string Label => $"{Caption} · {Dimensions} · {Timestamp}";

    public bool Matches(string query, RecentShape shape)
    {
        int w = Image.PixelWidth, h = Image.PixelHeight;
        if (shape == RecentShape.Landscape && w <= h || shape == RecentShape.Portrait && w >= h ||
            shape == RecentShape.Square && w != h)
            return false;
        string key = $"{Name} {Output} {Timestamp} {w}x{h}";
        return query.Replace('×', 'x').Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(term => key.Contains(term, StringComparison.OrdinalIgnoreCase));
    }
}

internal enum RecentShape { All, Landscape, Portrait, Square }
internal enum RecentSort { Latest, Oldest, Largest, Smallest }

/// <summary>Opt-in, UI-thread-only references to completed outputs. Never retains a desktop or editor session.</summary>
internal sealed class RecentImages
{
    internal const long Capacity = 24_000_000;
    private readonly List<RecentImage> entries = [];
    public IReadOnlyList<RecentImage> Entries => entries;
    internal long Revision { get; private set; }
    public long Pixels { get; private set; }
    public int Limit { get; private set; } = 10;
    public bool Enabled { get; private set; }

    public void Configure(bool enabled, int limit)
    {
        if (limit is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(limit));
        Limit = limit;
        Enabled = enabled;
        if (!enabled)
            Clear();
        else
            Trim();
    }

    public RecentImage[] Filter(string query, RecentShape shape, RecentSort sort, bool starredOnly = false)
    {
        var matches = entries.Where(item => (!starredOnly || item.Starred) && item.Matches(query, shape));
        // Entries are newest first even when the clock repeats or moves backwards.
        return (sort switch
        {
            RecentSort.Oldest => matches.Reverse(),
            RecentSort.Largest => matches.OrderByDescending(item => item.Pixels),
            RecentSort.Smallest => matches.OrderBy(item => item.Pixels),
            _ => matches
        }).ToArray();
    }

    // Metadata changes must also invalidate an opted-in automatic snapshot.
    public void Rename(RecentImage entry, string name)
    {
        int index = entries.FindIndex(item => ReferenceEquals(item, entry));
        if (index >= 0 && name.Length <= 60 && !name.Any(char.IsControl) && entry.Name != name.Trim())
        {
            entries[index] = entry with { Name = name.Trim() };
            Revision++;
        }
    }

    public void SetStarred(IEnumerable<RecentImage> selected, bool starred)
    {
        var targets = new HashSet<RecentImage>(selected, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < entries.Count; i++)
            if (targets.Contains(entries[i]) && entries[i].Starred != starred)
            {
                entries[i] = entries[i] with { Starred = starred };
                Revision++;
            }
    }

    public void RemoveSelected(IEnumerable<RecentImage> selected)
    {
        var targets = new HashSet<RecentImage>(selected, ReferenceEqualityComparer.Instance);
        for (int i = entries.Count - 1; i >= 0; i--)
            if (targets.Contains(entries[i]))
                Remove(i);
    }

    public bool Remember(BitmapSource image, string? output = null)
    {
        if (!Enabled)
            return false;
        var entry = new RecentImage(image, DateTime.Now) { Output = output ?? Ui.RecentImages };
        if (!image.IsFrozen || entry.Pixels > Capacity)
            return false;
        int current = entries.FindIndex(item => ReferenceEquals(item.Image, image));
        if (current >= 0)
        {
            entry = entry with { Name = entries[current].Name, Starred = entries[current].Starred };
            Remove(current);
        }
        Revision++;
        entries.Insert(0, entry);
        Pixels += entry.Pixels;
        Trim();
        return true;
    }

    public void Restore(RecentImage[] images)
    {
        Clear();
        foreach (var item in images)
        {
            entries.Add(item);
            Pixels += item.Pixels;
        }
        Trim();
    }

    private void Trim()
    {
        while (entries.Count > Limit || Pixels > Capacity)
            Remove(entries.Count - 1);
    }

    public void Remove(int index)
    {
        Pixels -= entries[index].Pixels;
        entries.RemoveAt(index);
        Revision++;
    }

    public void Clear()
    {
        entries.Clear();
        Revision++;
        Pixels = 0;
    }
}
