using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public class ArchiveTests
{
    [Fact]
    public Task PrivateSnapshotRestoresPixelsAndSurvivesInterruptedReplacement() => StaThread.Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var archive = new RecentArchive(dir.FullName);
            var a = new RecentImage(new Whiteboard(5, 4, false).Create(), DateTime.Now);
            var b = new RecentImage(new Whiteboard(3, 2, true).Create(), new DateTime(2100, 6, 15, 12, 34, 56, DateTimeKind.Local));
            Assert.Throws<InvalidDataException>(() => archive.Save(Enumerable.Repeat(a, 21).ToArray(), default));
            archive.Save([a, b], default);
            var path = Assert.Single(dir.GetFiles()).FullName;
            File.WriteAllText(path + ".pending", "interrupted");
            Assert.Throws<OperationCanceledException>(() => archive.Save([b], new(true)));
            var entries = archive.Load(default);
            Assert.Equal([20L, 6L], entries.Select(x => x.Pixels));
            Assert.Equal(a.Created, entries[0].Created);
            Assert.Equal(b.Created, entries[1].Created);
            var pixels = new byte[80];
            entries[0].Image.CopyPixels(pixels, 20, 0);
            Assert.All(pixels, p => Assert.Equal(255, p));
            var recent = new RecentImages();
            recent.Configure(true, 1);
            recent.Restore(entries);
            Assert.Equal(20, recent.Pixels);
            archive.Save([b], default);
            Assert.Single(dir.GetFiles());
            Assert.Equal(6, Assert.Single(archive.Load(default)).Pixels);
            var raw = File.ReadAllBytes(path);
            raw[^1] ^= 1;
            File.WriteAllBytes(path, raw);
            Assert.Throws<CryptographicException>(() => archive.Load(default));
            archive.Delete();
            Assert.Empty(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    });

    [Fact]
    public Task LegacyVerifiesTheSelectedIndexAndNeverWritesBack() => StaThread.Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var index = Path.Combine(dir.FullName, "index.json");
            string id = Guid.NewGuid().ToString("N");
            var png = CaptureOutput.EncodeClipboardPng(new Whiteboard(3, 2, false).Create()).ToArray();
            File.WriteAllBytes(Path.Combine(dir.FullName, id + ".png"), png);
            string hash = Convert.ToHexStringLower(SHA256.HashData(png));
            var local = new DateTime(2100, 6, 15, 12, 34, 56, DateTimeKind.Local);
            long capturedAtMs = new DateTimeOffset(local).ToUnixTimeMilliseconds();
            void Write(string key, string sha) => File.WriteAllText(index, JsonSerializer.Serialize(new
            {
                format = "pinora-recent-v1",
                entries = new[] { new { sequence = 5, id = key, width = 3, height = 2, bytes = png.Length, sha256 = sha, capturedAtMs } }
            }));
            Write("../" + id[3..], hash);
            Assert.Throws<InvalidDataException>(() => RecentArchive.Legacy(index, 1, default));
            Write(id, "wrong");
            Assert.Throws<InvalidDataException>(() => RecentArchive.Legacy(index, 1, default));
            Write(id, hash);
            string original = File.ReadAllText(index);
            var culture = new CultureInfo("ar-SA", false);
            culture.DateTimeFormat.Calendar = new UmAlQuraCalendar();
            CultureInfo.CurrentCulture = culture;
            var item = Assert.Single(RecentArchive.Legacy(index, 1, default));
            Assert.Equal(6, item.Pixels);
            Assert.Equal(local, item.Created);
            Assert.Equal("2100-06-15 12:34:56", item.Timestamp);
            Assert.Equal(original, File.ReadAllText(index));
            Assert.Equal(2, dir.GetFiles().Length);
        }
        finally { dir.Delete(true); }
    });
}
