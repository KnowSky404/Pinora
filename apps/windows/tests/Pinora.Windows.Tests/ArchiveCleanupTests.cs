using System.IO;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ArchiveCleanupTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();

    public void Dispose() => folder.Delete(true);

    private static void MustFail(Action cleanup) =>
        Assert.True(Record.Exception(cleanup) is IOException or UnauthorizedAccessException,
            "Cleanup must report an inaccessible storage location.");

    [Fact]
    public void CleanupOnlyRemovesTheSelectedArchiveAndItsPendingWrite()
    {
        var id = Guid.NewGuid();
        string current = $"Pinora-auto-{id:N}.dpapi";
        string other = $"Pinora-auto-{Guid.NewGuid():N}.dpapi";
        const string manual = "recent-v1.dpapi";
        const string groups = "pin-groups-v1.dpapi";
        string[] neighbors = [other, other + ".pending", "recent-v2.dpapi", current + ".bak"];
        foreach (var name in neighbors.Concat([current, current + ".pending", manual, manual + ".pending", groups]))
            File.WriteAllBytes(Path.Combine(folder.FullName, name), []);

        var cache = new RecentArchive(folder.FullName, id);
        cache.Delete();
        cache.Delete();
        Assert.Equal(neighbors.Concat([manual, manual + ".pending", groups]).Order(), folder.GetFiles().Select(f => f.Name).Order());

        new RecentArchive(folder.FullName).Delete();
        Assert.Equal(neighbors.Append(groups).Order(), folder.GetFiles().Select(f => f.Name).Order());
        var store = new PinWindows.GroupStore(folder.FullName);
        store.Forget();
        store.Forget();
        Assert.Equal(neighbors.Order(), folder.GetFiles().Select(f => f.Name).Order());
    }

    [Fact]
    public void MissingParentsAreNotCreated()
    {
        var root = Path.Combine(folder.FullName, "absent", "history");
        new RecentArchive(root).Delete();
        new RecentArchive(root, Guid.NewGuid()).Delete();
        new PinWindows.GroupStore(root).Forget();
        Assert.Empty(folder.GetFileSystemInfos());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FileInPlaceOfFolderIsNotAMissingArchive(bool groups, bool nested)
    {
        var file = Path.Combine(folder.FullName, "blocked");
        File.WriteAllBytes(file, []);
        var root = nested ? Path.Combine(file, "history") : file;
        if (groups) MustFail(new PinWindows.GroupStore(root).Forget);
        else MustFail(new RecentArchive(root).Delete);
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExclusiveLockReportsFailureAndAllowsRetryAfterClose(bool pending)
    {
        var id = Guid.NewGuid();
        var cache = new RecentArchive(folder.FullName, id);
        var target = Path.Combine(folder.FullName, $"Pinora-auto-{id:N}.dpapi");
        File.WriteAllBytes(target, []);
        var locked = pending ? target + ".pending" : target;
        using (File.Open(locked, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            MustFail(cache.Delete);
        Assert.True(File.Exists(locked));
        Assert.True(File.Exists(target));
        cache.Delete();
        cache.Delete();
        Assert.Empty(folder.GetFiles());
    }
}
