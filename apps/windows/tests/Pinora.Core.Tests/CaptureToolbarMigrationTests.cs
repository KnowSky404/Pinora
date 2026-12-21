using System.Text.Json;
using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class CaptureToolbarMigrationTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(folder.FullName, "capture.json");
    public void Dispose() => folder.Delete(true);

    private CapturePreferences Open(string fields)
    {
        string original = """{"version":1,"theme":"dark","delaySeconds":6,"rememberStyles":true""" + fields + "}";
        File.WriteAllText(FileName, original);
        var settings = CapturePreferences.Read(FileName);
        _ = settings.EffectiveToolbar.Toggle("ocr").Project(ToolbarSurface.Capture, compact: true);
        Assert.Equal(original, File.ReadAllText(FileName));
        return settings;
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"toolbarOverrides\":null")]
    [InlineData(",\"toolbarOverrides\":\"Export,Save,Loupe,Stale\"")]
    [InlineData(",\"toolbarLayout\":false,\"toolbar\":[1]")]
    public void MissingOrUnusableDataKeepsAlphaDefaults(string fields) =>
        Assert.Equal(ToolbarLayout.Default, Open(fields).EffectiveToolbar);

    [Fact]
    public void HistoricOverridesInvertDefaultLevelsOnlyOnce()
    {
        var layout = Open(""","toolbarOverrides":"Arrow,Arrow,AreaBrush,Select,Undo,Style,Ocr,Export,Copy,Save" """).EffectiveToolbar;
        Assert.Equal(new[] { "ocr", "scroll" }, layout.Project(ToolbarSurface.Capture).Primary);
        Assert.Equal(new[] { "redo", "ocr", "arrow", "area-brush", "select" }, layout.Project(ToolbarSurface.Pin).Primary);
        Assert.Contains("undo,options", layout.Secondary);
    }

    [Fact]
    public void RollbackKeepsHistoricStyleFlagAndOmitsInvalidEmptyOverride()
    {
        var settings = Open(""","toolbarOverrides":"","collapseInlineStyle":true """);
        Assert.Equal(ToolbarLayout.Default, settings.EffectiveToolbar);
        settings.Save(FileName);
        var root = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(FileName));
        Assert.True(root.GetProperty("collapseInlineStyle").GetBoolean());
        Assert.False(root.TryGetProperty("toolbarOverrides", out _));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"primary\":\"scan\"}")]
    [InlineData("{\"version\":1,\"groups\":42}")]
    [InlineData("{\"version\":1,\"primary\":null}")]
    public void MalformedLayoutFallsBackToAlphaThenHistoric(string record)
    {
        var settings = Open(""","toolbar":{"order":"size,scan,size,unknown","overflowOnly":"upload,scan"},"toolbarOverrides":"Scan,Scroll,Number","toolbarLayout":""" + record);
        var layout = settings.EffectiveToolbar;
        Assert.Equal(new[] { "size", "quick-save", "scroll", "history" }, layout.Project(ToolbarSurface.Capture).Primary);
        Assert.Contains("number", layout.Project(ToolbarSurface.Inline).Primary);
        Assert.Contains("scan", layout.Secondary);
        Assert.Equal("dark", settings.Theme);
    }

    [Fact]
    public void VersionedOrderWinsAndExplicitSaveRetainsRollbackKeys()
    {
        var settings = Open(""","toolbar":{"order":"size,scan","overflowOnly":"scan"},"toolbarOverrides":"Arrow,Undo","toolbarLayout":{"version":1,"primary":"scan,scan,Copy,unknown","secondary":"scan,ocr,arrow,Export","groups":"drawing,drawing,read"}""");
        var layout = settings.EffectiveToolbar;
        Assert.Equal("arrow,ocr", layout.Secondary);
        Assert.Equal("scan", layout.Project(ToolbarSurface.Capture).Primary.First());
        settings.Save(FileName);
        string saved = File.ReadAllText(FileName);
        var read = CapturePreferences.Read(FileName);
        Assert.Equal(layout, read.EffectiveToolbar);
        Assert.Equal(6, read.DelaySeconds);
        Assert.Equal("dark", read.Theme);
        Assert.Equal(new CaptureToolbarPreferences("size,scan", "scan"), read.Toolbar);
        Assert.Equal("Arrow,Undo", read.ToolbarOverrides);
        read.Save(FileName);
        Assert.Equal(saved, File.ReadAllText(FileName));
    }

    [Fact]
    public void BackgroundStyleUpdatesDoNotCommitMigration()
    {
        var settings = Open(""","toolbarOverrides":"Arrow" """);
        var changed = settings.SaveStyles(FileName, new() { ["Arrow"] = new(2) });
        var before = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(FileName));
        Assert.False(before.TryGetProperty("toolbarLayout", out _));
        Assert.False(before.TryGetProperty("toolbar", out _));
        Assert.Equal("Arrow", before.GetProperty("toolbarOverrides").GetString());
        changed.Save(FileName);
        var after = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(FileName));
        Assert.Equal(1, after.GetProperty("toolbarLayout").GetProperty("version").GetInt32());
        Assert.Equal(settings.EffectiveToolbar, CapturePreferences.Read(FileName).EffectiveToolbar);
    }
}
