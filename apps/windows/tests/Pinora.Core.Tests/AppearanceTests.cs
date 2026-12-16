using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class AppearanceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(folder.FullName, "capture.json");
    public void Dispose() => folder.Delete(true);

    [Fact]
    public void MenuOverridesSurviveStyleSavesAndRejectInvalidChanges()
    {
        var prefs = new CapturePreferences { ToolbarOverrides = "Scan,Pin,Pencil", CollapseInlineStyle = true,
            RememberStyles = true };
        prefs.Save(FileName);
        prefs.SaveStyles(FileName, new() { ["Arrow"] = new(3) });
        var saved = CapturePreferences.Read(FileName);
        Assert.Equal(prefs.ToolbarOverrides, saved.ToolbarOverrides);
        Assert.True(saved.CollapseInlineStyle);
        foreach (var bad in new[] { "Ocr,Ocr", "Unknown", "Arrow,", "" })
            Assert.Throws<InvalidDataException>(() => (prefs with { ToolbarOverrides = bad }).Save(FileName));
        Assert.Equal(prefs.ToolbarOverrides, CapturePreferences.Read(FileName).ToolbarOverrides);
    }

    [Fact]
    public void OldSettingsKeepOriginalAppearanceAndDoNotAutoWrite()
    {
        const string legacy = """{"version":1,"shortcutDigit":9,"format":"png","jpegQuality":90}""";
        File.WriteAllText(FileName, legacy);
        var old = CapturePreferences.Read(FileName);
        Assert.Equal(new CapturePreferences(), old);
        Assert.Same(old, old.SaveStyles(FileName, new() { ["Arrow"] = new(2) }));
        Assert.Equal(legacy, File.ReadAllText(FileName));
    }

    [Fact]
    public void RememberChangesOnlyStylesAndSkipsUnchangedOrExternalEdits()
    {
        var settings = new CapturePreferences(3, "webp") { Theme = "system", PinOpacity = 45,
            PinLocked = true, RememberStyles = true, DefaultStyle = new(3, 4, 1) };
        settings.Save(FileName);
        var next = settings.SaveStyles(FileName, new() { ["Arrow"] = new(4, 5, 2, 45) });
        var read = CapturePreferences.Read(FileName);
        Assert.Equal(settings, read with { ToolStyles = null });
        Assert.Equal(new AnnotationPreset(4, 5, 2, 45), read.ToolStyles!["Arrow"]);
        Assert.Same(next, next.SaveStyles(FileName, read.ToolStyles));
        Assert.Equal(settings, read.SaveStyles(FileName, new()));
        var changed = settings with { Theme = "dark" };
        changed.Save(FileName);
        Assert.Throws<InvalidDataException>(() => settings.SaveStyles(FileName, new() { ["Blur"] = new(2) }));
        Assert.Equal(changed, CapturePreferences.Read(FileName));
    }

    [Fact]
    public void PreviousStyleMemoryAcceptsMissingDefaultsButPreservesUnknownSettings()
    {
        const string old = """{"version":1,"rememberStyles":true,"format":"png","jpegQuality":90}""";
        File.WriteAllText(FileName, old);
        var prefs = CapturePreferences.Read(FileName);
        var next = prefs.SaveStyles(FileName, new() { ["Line"] = new(2) });
        Assert.Equal(2, next.ToolStyles!["Line"].Color);
        string future = old.Replace("}", ",\"future\":true}");
        File.WriteAllText(FileName, future);
        Assert.Throws<System.Text.Json.JsonException>(() => prefs.SaveStyles(FileName, new() { ["Line"] = new(2) }));
        Assert.Equal(future, File.ReadAllText(FileName));
    }

    [Fact]
    public void PinAndToolbarLimitsRoundTrip()
    {
        var settings = new CapturePreferences { RecoverableClosedPins = 10, PinThumbnailSize = 1024,
            PaletteOrder = "321054", FilePathAsText = true, StartTool = "Polyline", ShowToolOptions = true, EditOnDone = true,
            PinBorderWidth = 12, PinBorderColor = "#abCD12", PinBorderDashed = true, ToolbarAlignment = "left" };
        settings.Save(FileName);
        Assert.Equal(settings, CapturePreferences.Read(FileName));
    }

    [Fact]
    public void ExplicitBorderlessPinsSurviveTheOnePixelDefault()
    {
        var settings = new CapturePreferences { PinBorderWidth = 0 };
        settings.Save(FileName);
        Assert.Equal(1, new CapturePreferences().PinBorderWidth);
        Assert.Contains("pinBorderWidth", File.ReadAllText(FileName));
        Assert.Equal(settings, CapturePreferences.Read(FileName));
        Assert.Throws<InvalidDataException>(() => (settings with { PinBorderWidth = -1 }).Save(FileName));
    }

    [Fact]
    public void InvalidDataCannotReplaceGoodSettings()
    {
        var valid = new CapturePreferences();
        valid.Save(FileName);
        foreach (var bad in new[] {
            valid with { RecoverableClosedPins = 0 }, valid with { RecoverableClosedPins = 11 },
            valid with { PinBorderWidth = 13 }, valid with { PinBorderColor = "#AAZZAA" },
            valid with { PinThumbnailSize = 31 }, valid with { PinThumbnailSize = 1025 },
            valid with { ToolbarAlignment = "up" },
            valid with { PaletteOrder = "000123" }, valid with { StartTool = "not-a-tool" },
            valid with { Theme = "unknown" }, valid with { PinOpacity = 19 },
            valid with { DefaultStyle = new(Width: 17) },
            valid with { ToolStyles = new() { ["Arrow"] = new() } },
            valid with { RememberStyles = true, ToolStyles = new() { ["private text"] = new() } }
        })
            Assert.Throws<InvalidDataException>(() => bad.Save(FileName));
        Assert.Equal(valid, CapturePreferences.Read(FileName));
        Assert.Single(folder.GetFiles());
    }
}
