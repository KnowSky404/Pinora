using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class PreferenceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(folder.FullName, "capture.json");

    [Fact]
    public void ReplacingPreferencesPreservesTheDisabledShortcut()
    {
        new CapturePreferences().Save(FileName);
        CapturePreferences settings = new(null, "jpeg", 81, 3);
        settings.Save(FileName);
        Assert.Equal(settings, CapturePreferences.Read(FileName));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public void LegacyImportOnlyReadsSupportedFields()
    {
        const string json = """
            {"version":1,"shortcutEnabled":true,"shortcut":"CommandOrControl+Shift+Digit3",
             "defaultFormat":"jpeg","remoteOcrEnabled":true,"ocrEngine":"remote"}
            """;
        File.WriteAllText(FileName, json);
        Assert.Equal(new CapturePreferences(3, "jpeg"), CapturePreferences.Read(FileName, true));
        Assert.Equal(json, File.ReadAllText(FileName));
    }

    [Theory]
    [InlineData("{\"version\":2}")]
    [InlineData("{\"version\":1,\"defaultFormat\":\"webp\"}")]
    [InlineData("{\"version\":1,\"shortcutEnabled\":true,\"shortcut\":\"Alt+A\",\"defaultFormat\":\"png\"}")]
    public void IncompatibleImportFailsWithoutChangingSource(string json)
    {
        File.WriteAllText(FileName, json);
        Assert.Throws<InvalidDataException>(() => CapturePreferences.Read(FileName, true));
        Assert.Equal(json, File.ReadAllText(FileName));
    }

    [Fact]
    public void LegacyNameTemplateRoundTripsWithoutAdoptingDirectory()
    {
        File.WriteAllText(FileName, """
            {"version":1,"shortcutEnabled":false,"defaultFormat":"png","outputNameTemplate":"Doc_$seq$",
             "quickSaveDirectory":"private-path"}
            """);
        var settings = CapturePreferences.Read(FileName, legacy: true);
        Assert.Equal("Doc_$seq$", settings.OutputNameTemplate);
        string native = Path.Combine(folder.FullName, "native.json");
        settings.Save(native);
        Assert.Equal(settings, CapturePreferences.Read(native));
        Assert.DoesNotContain("private-path", File.ReadAllText(native));
        Assert.Throws<InvalidDataException>(() => (settings with { OutputNameTemplate = "NUL" }).Save(native));
        Assert.Equal(settings, CapturePreferences.Read(native));
    }

    [Fact]
    public void InvalidPreferencesNeverReplaceValidData()
    {
        new CapturePreferences().Save(FileName);
        Assert.Throws<InvalidDataException>(() => new CapturePreferences(10).Save(FileName));
        Assert.Equal(new CapturePreferences(), CapturePreferences.Read(FileName));
    }

    public void Dispose() => folder.Delete(true);
}
