using System.Diagnostics;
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
        string current = $"Pinora-Preview-auto-{id:N}.dpapi";
        string other = $"Pinora-Preview-auto-{Guid.NewGuid():N}.dpapi";
        string rc = $"Pinora-auto-{id:N}.dpapi";
        const string manual = "recent-v1.dpapi";
        const string groups = "pin-groups-v1.dpapi";
        string[] neighbors = [other, other + ".pending", rc, rc + ".pending", "recent-v2.dpapi", current + ".bak"];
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

    [Fact]
    public void NeitherStorageNorCleanupFollowsAnAncestorJunction()
    {
        var data = folder.CreateSubdirectory("data");
        var real = data.CreateSubdirectory("history");
        var archive = new RecentArchive(real.FullName, Guid.NewGuid());
        archive.Save([], default);
        File.WriteAllBytes(Path.Combine(real.FullName, "recent-v1.dpapi"), []);
        File.WriteAllBytes(Path.Combine(real.FullName, "pin-groups-v1.dpapi"), []);
        using var create = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /c mklink /J link data")
        {
            WorkingDirectory = folder.FullName,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        })!;
        Assert.True(create.WaitForExit(10000));
        Assert.Equal(0, create.ExitCode);
        string link = Path.Combine(folder.FullName, "link");
        try
        {
            var root = Path.Combine(link, "history");
            var groups = new PinWindows.GroupStore(root);
            MustFail(() => groups.Read());
            MustFail(groups.Forget);
            MustFail(new RecentArchive(root).Delete);
            MustFail(() => new RecentArchive(root, Guid.NewGuid()).Save([], default));
            Assert.Equal(3, real.GetFiles().Length);
            Assert.Empty(archive.Load(default));
        }
        finally { Directory.Delete(link); }
    }

    public static IEnumerable<object[]> InvalidTargets()
    {
        // File symlink creation requires Developer Mode or a specific privilege on Windows.
        bool links = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ||
            Environment.GetEnvironmentVariable("PINORA_TEST_FILE_LINKS") == "1";
        foreach (string file in new[] { "recent-v1.dpapi", "recent-v1.dpapi.pending", "pin-groups-v1.dpapi" })
        {
            yield return [file, false];
            if (links) yield return [file, true];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidTargets))]
    public void CleanupDoesNotRemoveDirectoriesOrFileLinks(string file, bool link)
    {
        string path = Path.Combine(folder.FullName, file);
        string target = Path.Combine(folder.FullName, "neighbour");
        if (link)
        {
            File.WriteAllBytes(target, [7, 8, 9]);
            File.CreateSymbolicLink(path, target);
        }
        else Directory.CreateDirectory(path);

        if (file.StartsWith("pin-", StringComparison.Ordinal))
        {
            var groups = new PinWindows.GroupStore(folder.FullName);
            MustFail(() => groups.Read());
            MustFail(groups.Forget);
        }
        else MustFail(new RecentArchive(folder.FullName).Delete);
        if (link)
        {
            Assert.Equal(target, new FileInfo(path).LinkTarget);
            Assert.Equal([7, 8, 9], File.ReadAllBytes(target));
        }
        else Assert.True(Directory.Exists(path));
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
        var target = Path.Combine(folder.FullName, $"Pinora-Preview-auto-{id:N}.dpapi");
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
