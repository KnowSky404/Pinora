using System;
using System.Collections.Generic;
using System.Windows.Media.Imaging;

namespace Pinora.App.Workflows;

internal sealed record RecentImage(BitmapSource Image, DateTime Created)
{
    public long Pixels => (long)Image.PixelWidth * Image.PixelHeight;
    public string Label => $"{Created:T}    {Image.PixelWidth} × {Image.PixelHeight}";
}

/// <summary>Opt-in, UI-thread-only references to completed outputs. Never retains a desktop or editor session.</summary>
internal sealed class RecentImages
{
    internal const long Capacity = 24_000_000;
    private readonly List<RecentImage> entries = [];
    public IReadOnlyList<RecentImage> Entries => entries;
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

    public bool Remember(BitmapSource image)
    {
        if (!Enabled)
            return false;
        var entry = new RecentImage(image, DateTime.Now);
        if (!image.IsFrozen || entry.Pixels > Capacity)
            return false;
        int current = entries.FindIndex(item => ReferenceEquals(item.Image, image));
        if (current >= 0)
            Remove(current);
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
    }

    public void Clear()
    {
        entries.Clear();
        Pixels = 0;
    }
}
