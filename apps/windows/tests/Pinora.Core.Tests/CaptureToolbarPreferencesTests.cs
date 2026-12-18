using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class CaptureToolbarPreferencesTests
{
    [Fact]
    public void DefaultAndPartialOrderKeepEveryOptionalActionReachable()
    {
        Assert.Equal(new[] { "quick-save", "scan", "scroll", "upload", "size", "history" },
            new CaptureToolbarPreferences().OrderedActions());
        var layout = new CaptureToolbarPreferences("size,scan", "upload");
        Assert.Equal(new[] { "size", "scan", "quick-save", "scroll", "upload", "history" },
            layout.OrderedActions());
        Assert.True(layout.IsOverflowOnly("upload"));
        Assert.False(layout.IsOverflowOnly("size"));
    }

    [Theory]
    [InlineData("pin", "")]
    [InlineData("scan,scan", "")]
    [InlineData("", "copy")]
    [InlineData("", "scan,")]
    public void InvalidOrCoreActionIdsCannotBePersisted(string order, string overflowOnly)
    {
        Assert.False(new CaptureToolbarPreferences(order, overflowOnly).Valid);
    }

    [Fact]
    public void KnownSchemaNormalizesOnlyToolbarIds()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "capture.json");
            File.WriteAllText(path, """
                {"version":1,"theme":"dark","jpegQuality":74,"toolbar":
                  {"order":"size,unknown,scan,size","overflowOnly":"oops,upload,upload"}}
                """);
            var settings = CapturePreferences.Read(path);
            Assert.Equal("dark", settings.Theme);
            Assert.Equal(74, settings.JpegQuality);
            Assert.Equal(new CaptureToolbarPreferences("size,scan", "upload"), settings.Toolbar);
            settings.Save(path);
            Assert.Equal(settings, CapturePreferences.Read(path));

            File.WriteAllText(path, """{"version":2,"toolbar":{"order":"other,other"}}""");
            Assert.Throws<InvalidDataException>(() => CapturePreferences.Read(path));
            File.WriteAllText(path, """{"version":1,"theme":"unknown","toolbar":{"order":"other,other"}}""");
            Assert.Throws<InvalidDataException>(() => CapturePreferences.Read(path));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void LayoutRoundTripsAndOlderV1FilesKeepDefaults()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "capture.json");
            File.WriteAllText(path, """{"version":1}""");
            Assert.Equal(new CaptureToolbarPreferences(), CapturePreferences.Read(path).Toolbar);
            var settings = new CapturePreferences { Toolbar = new("upload,scan", "size") };
            settings.Save(path);
            Assert.Equal(settings, CapturePreferences.Read(path));
        }
        finally { temp.Delete(true); }
    }
}
