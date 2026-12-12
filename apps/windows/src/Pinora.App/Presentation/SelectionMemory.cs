using System;
using System.Collections.Generic;
using System.Linq;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal sealed class SelectionMemory
{
    private (PixelRect Bounds, double Scale)[] layout = [];
    public Dictionary<string, PixelRect> Presets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public CapturedFrame[]? Replay { get; private set; }
    public void CheckLayout((PixelRect Bounds, double Scale)[] next)
    {
        if (!next.SequenceEqual(layout))
        {
            Clear();
            layout = next;
        }
    }

    public void Clear()
    {
        Presets.Clear();
        Forget();
    }

    public void Forget() => Replay = null;

    public bool Remember(CapturedFrame[] frames)
    {
        if (frames.Sum(f => f.Bounds.Area) > 24_000_000)
            return false;
        Replay = frames;
        return true;
    }

    public bool Store(string name, PixelRect region)
    {
        name = name.Trim();
        if (layout.Length == 0 || name.Length is 0 or > 40 || name.Any(char.IsControl) ||
            (Presets.Count >= 8 && !Presets.ContainsKey(name)) ||
            !SelectionTools.Fits(region, PixelRect.Enclose(layout.Select(x => x.Bounds)), layout.Select(x => x.Bounds)))
            return false;
        Presets[name] = region;
        return true;
    }
}
