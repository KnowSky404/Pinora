using System.IO;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class RecentOrderTests
{
    private static RecentImage Shot(int width, int minute) =>
        new(new Whiteboard(width, 4, false).Create(), new DateTime(2026, 1, 14, 12, minute, 0, DateTimeKind.Local))
        { Name = $"shot {width}", Starred = true };

    [Fact]
    public Task FilteringPreservesRecordOrderAcrossClockRollbackAndTies() => StaThread.Run(() =>
    {
        var recent = new RecentImages();
        var latest = Shot(8, 0);
        var middle = Shot(12, 10);
        var oldest = Shot(10, 10);
        recent.Restore([latest, Shot(9, 1) with { Starred = false }, middle, Shot(11, 5) with { Name = "other" }, oldest]);
        long revision = recent.Revision;
        RecentImage[] Filter(RecentSort sort) =>
            recent.Filter($"shot {latest.Created:yyyy-MM-dd}", RecentShape.Landscape, sort, true);

        Assert.Equal(new[] { latest, middle, oldest }, Filter(RecentSort.Latest));
        Assert.Equal(new[] { oldest, middle, latest }, Filter(RecentSort.Oldest));
        Assert.Equal(new[] { middle, oldest, latest }, Filter(RecentSort.Largest));
        Assert.Equal(new[] { latest, oldest, middle }, Filter(RecentSort.Smallest));
        Assert.Equal(revision, recent.Revision);
    });

    [Fact]
    public Task SnapshotRestoreTrimsByRecordOrderAndReuseMovesToFront() => StaThread.Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var archive = new RecentArchive(dir.FullName);
            archive.Save([Shot(8, 0), Shot(10, 1), Shot(12, 2)], default);
            var recent = new RecentImages();
            recent.Configure(true, 2);
            recent.Restore(archive.Load(default));
            Assert.Equal(new[] { "shot 8", "shot 10" },
                recent.Filter("", RecentShape.All, RecentSort.Latest).Select(item => item.Name));

            Assert.True(recent.Remember(recent.Entries[1].Image));
            Assert.Equal(new[] { "shot 10", "shot 8" },
                recent.Filter("", RecentShape.All, RecentSort.Latest, true).Select(item => item.Name));
            Assert.Equal(72L, recent.Pixels);
            recent.Configure(true, 1);
            Assert.Equal("shot 10", Assert.Single(recent.Entries).Name);
        }
        finally { dir.Delete(true); }
    });
}
