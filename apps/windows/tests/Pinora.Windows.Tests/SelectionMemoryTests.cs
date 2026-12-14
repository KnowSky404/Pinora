using System.Windows;
using System.Windows.Input;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class SelectionMemoryTests
{
    [Fact]
    public void LayoutAndDpiInvalidateSnapshotsAndNamedRegions()
    {
        var memory = new SelectionMemory();
        PixelRect area = new(-40, -20, 40, 20);
        memory.CheckLayout([(area, 1.5)]);
        Assert.Null(memory.Replay);
        CapturedFrame[] frames = [new(area, new byte[3200])];
        Assert.True(memory.Remember(frames));
        Assert.False(memory.Store(" ", area));
        Assert.False(memory.Store("outside", area with { X = 1 }));
        for (int i = 0; i < 8; i++)
            Assert.True(memory.Store($"Preset {i}", area));
        Assert.False(memory.Store("Extra", area));
        Assert.True(memory.Store("preset 0", area with { Width = 10 }));
        memory.CheckLayout([(area, 1.5)]);
        Assert.Same(frames, memory.Replay);
        Assert.Equal(10, memory.Presets["Preset 0"].Width);
        memory.CheckLayout([(area, 2)]);
        Assert.Null(memory.Replay);
        Assert.Empty(memory.Presets);
        Assert.True(memory.Remember(frames));
        memory.Forget();
        Assert.Null(memory.Replay);
    }

    [Fact]
    public void PreviewUsesFrontmostFrozenBoundsClippedToDesktop()
    {
        PixelRect desktop = new(-120, -20, 220, 100);
        ScrollTarget[] targets = [new(1, 1, new(-150, -30, 180, 60)), new(2, 2, desktop)];
        Assert.Equal(new PixelRect(-120, -20, 150, 50), WindowSnap.Preview(targets, default, desktop));
        Assert.Equal(desktop, WindowSnap.Preview(targets, new(30, 0), desktop));
        Assert.True(WindowSnap.Preview(targets, new(100, 0), desktop).IsEmpty);
        Assert.True(WindowSnap.Preview([], default, desktop).IsEmpty);
    }

    [Fact]
    public async Task SlowOrUnavailableProvidersFallBackToWindow()
    {
        var target = new ScrollTarget(1, 1, new(-50, 0, 100, 100));
        PixelRect inner = new(-5, 0, 10, 20);
        Assert.Equal(inner, await WindowSnap.Resolve(target, default, (_, _) => inner, 5000));
        Assert.Equal(target.Bounds, await WindowSnap.Resolve(target, default, (_, _) => throw new InvalidOperationException()));
        using var gate = new ManualResetEventSlim();
        try
        {
            Assert.Equal(target.Bounds, await WindowSnap.Resolve(target, default, (_, _) =>
            {
                gate.Wait(3000);
                return inner;
            }, 25));
            Assert.Equal(target.Bounds, await WindowSnap.Resolve(target, default, (_, _) => inner));
        }
        finally { gate.Set(); }
    }

    [Fact]
    public Task LoupeRebuildsAtDisplayEdge() => StaThread.Run(() =>
    {
        var loupe = new PixelLoupe();
        CapturedFrame frame = new(new(-5, 0, 5, 4), new byte[80]);
        foreach (var key in new[] { Key.F9, Key.F10, Key.F11, Key.Add, Key.Subtract, Key.F9, Key.F10 })
        {
            loupe.StyleKey(key);
            loupe.Sample(frame, new(-5, 0), default, new DpiScale(1.5, 1.5), new Size(320, 200));
            Assert.Equal(Visibility.Visible, loupe.Visibility);
        }
    });
}
