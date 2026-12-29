using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class CaptureAppearanceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(folder.FullName, "capture.json");
    public void Dispose() => folder.Delete(true);

    [Fact]
    public void OldAutomaticLoupeRetainsNativeDefaults()
    {
        File.WriteAllText(FileName, """{"version":1,"startWithLoupe":true}""");
        var old = CapturePreferences.Read(FileName);
        Assert.True(old.StartWithLoupe);
        Assert.Equal(new LoupePreferences(), old.Loupe);
        Assert.Equal(1, old.SelectionBorderWidth);
        Assert.Equal("#286447", old.SelectionBorderColor);
        Assert.Null(old.Export.ToStyle());
    }

    [Fact]
    public void StyleUpdatesPreserveCaptureAndExportDefaults()
    {
        var prefs = new CapturePreferences
        {
            Loupe = new(true, 15, 18, "crosshair", false, false, "hide"),
            SelectionBorderWidth = 12, SelectionBorderColor = "#FC1234",
            Export = new(12, 4, "#123456", 6, "#0000FF", 75, "#4080FF"), RememberStyles = true
        };
        prefs.Save(FileName);
        Assert.DoesNotContain("\"valid\"", File.ReadAllText(FileName));
        var read = CapturePreferences.Read(FileName);
        Assert.Equal(prefs, read);
        read.SaveStyles(FileName, new() { ["Arrow"] = new(1) });
        Assert.Equal(prefs, CapturePreferences.Read(FileName) with { ToolStyles = null });
        Assert.Equal(new OutputStyle(12, 4, 6, new(18, 52, 86), new PixelColor(64, 128, 255),
            new(0, 0, 255), 75), read.Export.ToStyle());
    }

    [Fact]
    public void InvalidFieldsCannotOverwriteGoodSettings()
    {
        var good = new CapturePreferences();
        good.Save(FileName);
        foreach (var bad in new[]
        {
            good with { Loupe = new(GridSize: 10) }, good with { Loupe = new(Scale: 19) },
            good with { Loupe = new(Marker: "other") }, good with { Loupe = new(Tips: "bad") },
            good with { Loupe = new(true), StartWithLoupe = true },
            good with { SelectionBorderWidth = 0 }, good with { SelectionBorderColor = "#123" },
            good with { Export = new(Radius: 16385) }, good with { Export = new(Border: -1) },
            good with { Export = new(Shadow: 1025) }, good with { Export = new(Opacity: 101) },
            good with { Export = new(Background: "invalid") }, good with { Export = new(ShadowColor: "#XX0000") }
        })
            Assert.Throws<InvalidDataException>(() => bad.Save(FileName));
        Assert.Equal(good, CapturePreferences.Read(FileName));
        Assert.Single(folder.GetFiles());
    }
}
