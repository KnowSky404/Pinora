using System.IO;
using System.Security.Cryptography;
using System.Text;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ProfilePersistenceTests
{
    [Fact]
    public void LayoutIsPrivateAndInvalidUpdatesNeverReplaceGoodData()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new PinWindows.GroupStore(dir.FullName);
            Assert.Null(store.Read());
            var pins = new PinWindows();
            Assert.True(pins.NameGroup(null, "私密草稿"));
            pins.ShiftGroup(4, -1);
            var saved = pins.Layout() with { Current = 4 };
            store.Save(saved);
            var file = Assert.Single(dir.GetFiles()).FullName;
            var bytes = File.ReadAllBytes(file);
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("私密草稿")));
            var other = new PinWindows();
            other.RestoreLayout(store.Read()!);
            Assert.Equal(4, other.CurrentGroup);
            Assert.Equal("私密草稿", other.Groups[2].Name);
            Assert.Throws<InvalidDataException>(() => store.Save(saved with { Current = 100 }));
            Assert.Throws<InvalidDataException>(() => store.Save(saved with { Folders = [new(1,"A"), new(4,"a")] }));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            bytes[^1] ^= 1;
            File.WriteAllBytes(file, bytes);
            Assert.Throws<CryptographicException>(() => store.Save(saved));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            store.Forget();
            Assert.Null(store.Read());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public Task MetadataChangesInvalidateAutoCacheAndRoundTripUnderDpapi() => StaThread.Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var archive = new RecentArchive(dir.FullName);
            var recent = new RecentImages();
            recent.Configure(true, 3);
            recent.Remember(new Whiteboard(40, 36, true).Create());
            archive.Save(recent.Entries.ToArray(), default);
            var path = Assert.Single(dir.GetFiles()).FullName;
            byte[] Plain() => ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            Assert.Equal(1, BitConverter.ToInt32(Plain()));
            var before = recent.Revision;
            recent.Rename(recent.Entries[0], "中文名称");
            recent.SetStarred(recent.Entries, true);
            Assert.Equal(before + 2, recent.Revision);
            archive.Save(recent.Entries.ToArray(), default);
            Assert.Equal(2, BitConverter.ToInt32(Plain()));
            var saved = Assert.Single(archive.Load(default));
            Assert.Equal("中文名称", saved.Name);
            Assert.True(saved.Starred);
            Assert.Throws<InvalidDataException>(() => archive.Save([saved with { Name = "bad\nname" }], default));
            Assert.Equal("中文名称", Assert.Single(archive.Load(default)).Name);
        }
        finally { dir.Delete(true); }
    });
}
