using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class HistoryEffectTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InaccessibleOldCacheCannotBeReportedAsRemoved(bool move)
    {
        var slot = new WindowsSecret("cache removal test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var root = Directory.CreateTempSubdirectory();
        using var identity = WindowsIdentity.GetCurrent();
        try
        {
            var parent = root.CreateSubdirectory("old");
            var old = parent.CreateSubdirectory("cache");
            var next = root.CreateSubdirectory("next");
            var cache = new AutoHistory(slot);
            Assert.True(cache.EnableOrMove(old.FullName, [], 2, default));
            var file = Assert.Single(old.GetFiles()).FullName;
            var original = File.ReadAllBytes(file);
            // Directory.Exists can fall back to listing the parent. Deny both queries on our fixtures only.
            Deny(old, FileSystemRights.ReadAttributes, () =>
                Deny(parent, FileSystemRights.ListDirectory, () =>
                {
                    Assert.False(Directory.Exists(old.FullName));
                    bool removed = move ? cache.EnableOrMove(next.FullName, [], 2, default) : cache.Disable();
                    Assert.False(removed);
                }));
            Assert.Equal(original, File.ReadAllBytes(file));
            var reopened = new AutoHistory(slot);
            if (move)
            {
                Assert.Empty(reopened.Open(default)!);
                Assert.Equal(next.FullName, reopened.Folder);
            }
            else Assert.Null(reopened.Open(default));
        }
        finally { slot.Forget(); root.Delete(true); }

        void Deny(DirectoryInfo folder, FileSystemRights rights, Action check)
        {
            var acl = folder.GetAccessControl(AccessControlSections.Access);
            var rule = new FileSystemAccessRule(identity.User!, rights, AccessControlType.Deny);
            acl.AddAccessRule(rule);
            folder.SetAccessControl(acl);
            try { check(); }
            finally
            {
                acl.RemoveAccessRuleSpecific(rule);
                folder.SetAccessControl(acl);
            }
        }
    }

    [Fact]
    public async Task TrayExitCanBeCancelledAndRetriedAfterUnlockingTheCache()
    {
        var slot = new WindowsSecret("automatic history test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cache = new AutoHistory(slot);
            cache.EnableOrMove(root.FullName, [], 2, default);
            var controller = new CaptureController(new PinWindows(), (_, error) => throw error, cache: cache);
            controller.Recent.Configure(true, 1);
            int warnings = 0;
            using (File.Open(Assert.Single(root.GetFiles()).FullName, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.True(Record.Exception(() => cache.Save([], 1, default)) is IOException or UnauthorizedAccessException);
                Assert.False(await controller.PrepareExit(() => { warnings++; return false; }));
                Assert.True(cache.PendingSave);
            }
            Assert.True(await controller.PrepareExit(() => throw new InvalidOperationException()));
            Assert.Equal(1, warnings);
            Assert.False(cache.PendingSave);
            Assert.Equal(1, cache.Current!.Limit);
        }
        finally { slot.Forget(); root.Delete(true); }
    }

    [Fact]
    public Task FailedClearRetriesEmptyListAndLatestLimitWithoutAnotherEdit() => StaThread.Run(() =>
    {
        var slot = new WindowsSecret("automatic history test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cache = new AutoHistory(slot);
            var item = new RecentImage(new Whiteboard(8, 7, true).Create(), DateTime.Now);
            cache.EnableOrMove(root.FullName, [item], 2, default);
            using (File.Open(Assert.Single(root.GetFiles()).FullName, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.True(Record.Exception(() => cache.Save([], 1, default)) is IOException or UnauthorizedAccessException);
                Assert.True(cache.PendingSave);
            }
            Assert.Single(new AutoHistory(slot).Open(default)!);
            cache.Save([], 1, default);
            Assert.False(cache.PendingSave);
            var reopened = new AutoHistory(slot);
            Assert.Empty(reopened.Open(default)!);
            Assert.Equal(1, reopened.Current!.Limit);
        }
        finally { slot.Forget(); root.Delete(true); }
    });

    [Fact]
    public Task RestoreMoveAndDisableCacheWithoutChangingManualSnapshot() => StaThread.Run(() =>
    {
        var slot = new WindowsSecret("automatic history test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cache = new AutoHistory(slot);
            Assert.Null(cache.Open(default));
            Assert.False(cache.Enabled);
            var item = new RecentImage(new Whiteboard(8, 7, true).Create(), DateTime.Now) { Name = "session", Starred = true };
            var manual = new RecentArchive(root.FullName);
            manual.Save([item], default);
            Assert.True(cache.EnableOrMove(root.FullName, [], 2, default));
            Assert.Empty(new AutoHistory(slot).Open(default)!);
            cache.Save([item], 1, default);
            var next = new AutoHistory(slot);
            var restored = Assert.Single(next.Open(default)!);
            Assert.Equal(56, restored.Pixels);
            Assert.Equal(item.Name, restored.Name);
            Assert.True(restored.Starred);
            Assert.Equal(1, next.Current!.Limit);
            var target = root.CreateSubdirectory("move");
            Assert.Throws<OperationCanceledException>(() => next.EnableOrMove(target.FullName, [item], 1, new(true)));
            Assert.Single(new AutoHistory(slot).Open(default)!);
            Assert.True(next.EnableOrMove(target.FullName, [item], 1, default));
            Assert.Single(root.GetFiles());
            Assert.Single(target.GetFiles());
            var again = new AutoHistory(slot);
            Assert.Single(again.Open(default)!);
            Assert.Equal(target.FullName, again.Folder);
            again.Save([], 1, default);
            Assert.Empty(new AutoHistory(slot).Open(default)!);
            Assert.True(again.Disable());
            Assert.Empty(target.GetFiles());
            Assert.Null(new AutoHistory(slot).Open(default));
            Assert.Single(manual.Load(default));
        }
        finally { slot.Forget(); root.Delete(true); }
    });

    [Fact]
    public Task CorruptCacheIsNotAutomaticallyReplacedOrDeleted() => StaThread.Run(() =>
    {
        var slot = new WindowsSecret("automatic history test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var root = Directory.CreateTempSubdirectory();
        try
        {
            new AutoHistory(slot).EnableOrMove(root.FullName, [], 1, default);
            string file = Assert.Single(root.GetFiles()).FullName;
            File.WriteAllBytes(file, [1,2,3]);
            var next = new AutoHistory(slot);
            Assert.Throws<CryptographicException>(() => next.Open(default));
            Assert.True(next.Failed);
            next.Save([], 1, default);
            Assert.False(next.Disable());
            Assert.Equal(new byte[] {1,2,3}, File.ReadAllBytes(file));
        }
        finally { slot.Forget(); root.Delete(true); }
    });

    [Fact]
    public Task WinRecordingAndGlobalConflict() => StaThread.Run(() =>
    {
        var key = PreferencesWindow.FromKey(Key.F23, ModifierKeys.Windows | ModifierKeys.Control | ModifierKeys.Alt);
        Assert.Equal("Win+Ctrl+Alt+F23", key.ToString());
        using var first = new HotkeyWindow(() => {}, () => {}, key);
        Assert.Equal(0, first.RegistrationError);
        using var duplicate = new HotkeyWindow(() => {}, () => {}, key);
        Assert.NotEqual(0, duplicate.RegistrationError);
        using var plain = new HotkeyWindow(() => {}, () => {}, CaptureShortcut.Parse("Ctrl+Alt+F23"));
        Assert.Equal(0, plain.RegistrationError);
    });

    [Fact]
    public async Task EditingRendersFromSourceAndPreservesLaterLayersAndUndo()
    {
        var data = new byte[48*48*4];
        new Random(17).NextBytes(data);
        var source = BitmapSource.Create(48,48,96,96,PixelFormats.Bgr32,null,data,48*4);
        source.Freeze();
        static async Task<byte[]> Pixels(AnnotationLayer layer)
        {
            var bytes = new byte[48*48*4];
            (await layer.FlattenAsync(default)).CopyPixels(bytes,48*4,0);
            return bytes;
        }
        foreach (var tool in new[] { MarkTool.Mosaic, MarkTool.Blur, MarkTool.Magnify })
        {
            var area = new Rect(4,4,36,36);
            var layer = new AnnotationLayer(source);
            await layer.ApplyEffect(tool, area, 2, false, default);
            var original = layer.Hit(new(10,10))!;
            var later = layer.Create(MarkTool.Redact, [new(20,20),new(32,32)], Brushes.Black, 2, "");
            layer.Add(later.Tool, later);
            var before = await Pixels(layer);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => layer.EditEffect(original, 6, true, new(true)));
            Assert.Same(original, layer.Hit(new(10,10)));
            await layer.EditEffect(original, 6, true, default);
            var expected = new AnnotationLayer(source);
            await expected.ApplyEffect(tool, area, 6, true, default);
            expected.Add(later.Tool, later);
            var after = await Pixels(layer);
            Assert.Equal(await Pixels(expected), after);
            Assert.False(before.SequenceEqual(after));
            Assert.Same(later, layer.Hit(new(24,24)));
            layer.Undo();
            Assert.Equal(before, await Pixels(layer));
            layer.Redo();
            Assert.Equal(after, await Pixels(layer));
            var patch = layer.Hit(new(15,15))!;
            await layer.ApplyEffect(MarkTool.Blur, new Rect(5,5,20,20), 3, false, default);
            await Assert.ThrowsAsync<InvalidOperationException>(() => layer.EditEffect(patch, 4, true, default));
        }
    }
}
