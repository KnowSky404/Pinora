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
        _ = settings.EffectiveToolbar.Place("ocr", null).Project(compact: true);
        Assert.Equal(original, File.ReadAllText(FileName));
        return settings;
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"toolbarOverrides\":null")]
    [InlineData(",\"toolbarOverrides\":\"Export,Save,Loupe,Stale\"")]
    [InlineData(",\"toolbarLayout\":false,\"toolbar\":[1]")]
    public void MissingOrUnusableDataUsesGroupedDefaults(string fields) =>
        Assert.Equal(ToolbarLayout.Default, Open(fields).EffectiveToolbar);

    [Fact]
    public void HistoricOverridesInvertDefaultLevelsOnlyOnce()
    {
        var layout = Open(""","toolbarOverrides":"Arrow,Arrow,AreaBrush,Select,Undo,Style,Ocr,Export,Copy,Save" """).EffectiveToolbar;
        Assert.Equal(new[] { "pin", "save", "annotate", "redo", "ocr", "scroll", "arrow", "area-brush", "select" }, layout.Project().Primary);
        Assert.Contains("edit/undo,edit/options", layout.Secondary);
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
    [InlineData("{\"version\":1,\"groups\":null}")]
    [InlineData("{\"version\":1,\"Groups\":null}")]
    [InlineData("{\"version\":2,\"primary\":\"scan\",\"secondary\":null}")]
    [InlineData("{\"version\":3,\"primary\":\"scan\",\"secondary\":\"\"}")]
    public void MalformedLayoutFallsBackToAlphaThenHistoric(string record)
    {
        var settings = Open(""","toolbar":{"order":"size,scan,size,unknown","overflowOnly":"upload,scan"},"toolbarOverrides":"Scan,Scroll,Number","toolbarLayout":""" + record);
        var layout = settings.EffectiveToolbar;
        Assert.Equal(new[] { "pin", "save", "annotate", "undo", "redo", "options", "size", "quick-save", "scroll", "history", "number" }, layout.Project().Primary);
        Assert.Contains("number", layout.Project().Primary);
        Assert.Contains("scan", layout.Secondary);
        Assert.Equal("dark", settings.Theme);
    }

    [Fact]
    public void UneditedV1UsesGroupedDefaultsButCustomOrderSurvivesWithoutGroups()
    {
        Assert.Equal(ToolbarLayout.Default, Open(""","toolbarLayout":{"version":1,"primary":"undo,redo"} """).EffectiveToolbar);
        var custom = Open(""","toolbarLayout":{"version":1,"primary":"ellipse,arrow","secondary":"scan"} """);
        var view = custom.EffectiveToolbar.Project();
        Assert.True(view.Row.ToList().IndexOf("ellipse") < view.Row.ToList().IndexOf("arrow"));
        Assert.Equal("scan", Assert.Single(view.Groups.Single(g => g.Id == "read").Children));
        custom.Save(FileName);
        Assert.Equal(custom.EffectiveToolbar, CapturePreferences.Read(FileName).EffectiveToolbar);
    }

    [Fact]
    public void VersionedOrderWinsAndExplicitSaveRetainsRollbackKeys()
    {
        var settings = Open(""","toolbar":{"order":"size,scan","overflowOnly":"scan"},"toolbarOverrides":"Arrow,Undo","toolbarLayout":{"version":1,"primary":"scan,scan,Copy,unknown","secondary":"scan,ocr,arrow,Export","groups":"drawing,drawing,read"}""");
        var layout = settings.EffectiveToolbar;
        Assert.Equal("drawing/arrow,read/ocr", layout.Secondary);
        Assert.Equal("scan", layout.Project().Primary[6]);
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
    public void V2RoundTripRetainsCustomParentOrderAndRollbackKeys()
    {
        var opened = Open(""","toolbar":{"order":"size,scan"},"toolbarOverrides":"Undo" """);
        var draft = ToolbarLayout.Default.Place("ellipse", "file").Swap("ellipse", "save").Swap("pin", "drawing");
        (opened with { ToolbarLayout = draft }).Save(FileName);
        var saved = CapturePreferences.Read(FileName);
        Assert.Equal(draft, saved.EffectiveToolbar);
        Assert.Equal("size,scan", saved.Toolbar.Order);
        Assert.Equal("Undo", saved.ToolbarOverrides);
        Assert.Equal("dark", saved.Theme);
        Assert.Equal(draft, saved.SaveStyles(FileName, new() { ["Arrow"] = new(2) }).EffectiveToolbar);
        Assert.Equal(draft, CapturePreferences.Read(FileName).EffectiveToolbar);
        (saved with { ToolbarLayout = ToolbarLayout.Default }).Save(FileName);
        Assert.Equal(ToolbarLayout.Default, CapturePreferences.Read(FileName).EffectiveToolbar);
    }

    [Fact]
    public void OnlyTheExactOldPresetUpgradesAndToolExpansionIsIndependent()
    {
        var old = new ToolbarLayout("pin,undo,redo,drawing,text,number,options,edit,read,file,region,more",
            "drawing/annotate,drawing/arrow,drawing/rectangle,drawing/ellipse,drawing/line,drawing/polyline," +
            "drawing/pencil,drawing/highlight,drawing/area-brush,drawing/select,drawing/eraser," +
            "edit/redact,edit/mosaic,edit/blur,edit/magnify,read/ocr,read/scan," +
            "file/save,file/quick-save,file/upload,region/size,region/scroll,more/history", Version: 2);
        CapturePreferences Read(ToolbarLayout toolbar) => Open(""","showToolOptions":false,"toolbarLayout":""" +
            JsonSerializer.Serialize(toolbar, JsonSerializerOptions.Web));
        var settings = Read(old);
        Assert.Equal(ToolbarLayout.Default, settings.EffectiveToolbar);
        Assert.True(settings.AutoExpandTools);
        var custom = old.Swap("arrow", "ellipse");
        Assert.Equal(custom, Read(custom).EffectiveToolbar);
        var restored = settings with { AutoExpandTools = false, ToolbarLayout = old, RememberStyles = true };
        restored.Save(FileName);
        Assert.False(CapturePreferences.Read(FileName).AutoExpandTools);
        Assert.Equal(old, CapturePreferences.Read(FileName).EffectiveToolbar);
        restored.SaveStyles(FileName, new() { ["Arrow"] = new(2) });
        Assert.Equal(old, CapturePreferences.Read(FileName).EffectiveToolbar);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("true")]
    public void MalformedHiddenFieldLeavesCustomPlacementAndBackgroundSavesIntact(string value)
    {
        var settings = Open(""","toolbarLayout":{"version":2,"primary":"text,file","secondary":"file/ellipse","hidden":""" + value + "}");
        var layout = settings.EffectiveToolbar;
        Assert.StartsWith("text,file,", layout.Primary);
        Assert.Equal("file", layout.GroupOf("ellipse"));
        Assert.Null(layout.Hidden);
        var updated = settings.SaveStyles(FileName, new() { ["Arrow"] = new(2) });
        using var disk = JsonDocument.Parse(File.ReadAllText(FileName));
        Assert.Equal(value, disk.RootElement.GetProperty("toolbarLayout").GetProperty("hidden").GetRawText());
        updated.Save(FileName);
        Assert.Equal(layout, CapturePreferences.Read(FileName).EffectiveToolbar);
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
        Assert.Equal(2, after.GetProperty("toolbarLayout").GetProperty("version").GetInt32());
        Assert.Equal(settings.EffectiveToolbar, CapturePreferences.Read(FileName).EffectiveToolbar);
    }
}
