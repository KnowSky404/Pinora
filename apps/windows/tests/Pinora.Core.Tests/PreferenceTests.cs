using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class PreferenceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(folder.FullName, "capture.json");

    [Fact]
    public void MissingV1FlagsKeepOldBehaviorAndNewFlagsRoundTrip()
    {
        File.WriteAllText(FileName, """{"version":1,"delaySeconds":4,"shortcutDigit":5}""");
        var previous = CapturePreferences.Read(FileName);
        Assert.Equal(new CapturePreferences(5, DelaySeconds: 4), previous);
        Assert.True(previous.SmartWindowSelection);
        Assert.True(previous.DoubleClickCopy);
        Assert.False(previous.StartWithLoupe);
        var next = previous with { SmartWindowSelection = false, StartWithLoupe = true, DoubleClickCopy = false };
        next.Save(FileName);
        Assert.Equal(next, CapturePreferences.Read(FileName));
        Assert.Throws<InvalidDataException>(() => (previous with { DelaySeconds = 31 }).Save(FileName));
        Assert.Equal(next, CapturePreferences.Read(FileName));
        Assert.Single(folder.GetFiles());
    }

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
    public void UnsupportedNativeVersionLeavesSourceIntact()
    {
        const string json = """{"version":2}""";
        File.WriteAllText(FileName, json);
        Assert.Throws<InvalidDataException>(() => CapturePreferences.Read(FileName));
        Assert.Equal(json, File.ReadAllText(FileName));
    }

    [Fact]
    public void NativeNameTemplateRoundTripsWithoutAdoptingLegacyDirectory()
    {
        File.WriteAllText(FileName, """
            {"version":1,"shortcutDigit":null,"format":"png","outputNameTemplate":"Doc_$seq$",
             "quickSaveDirectory":"private-path"}
            """);
        var settings = CapturePreferences.Read(FileName);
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

    [Theory]
    [InlineData("Control+Alt+KeyS", "Ctrl+Alt+S")]
    [InlineData("Shift+CommandOrControl+Digit2", "Ctrl+Shift+2")]
    [InlineData("Alt+Digit0", "Alt+0")]
    [InlineData("F24", "F24")]
    [InlineData("Shift+F1", "Shift+F1")]
    public void LegacyShortcutsNormalizeAndRoundTrip(string shortcut, string display)
    {
        var preferences = new CapturePreferences(null).WithShortcut(CaptureShortcut.Parse(shortcut));
        Assert.Equal(display, preferences.Shortcut?.ToString());
        string native = Path.Combine(folder.FullName, "native.json");
        preferences.Save(native);
        Assert.Equal(preferences, CapturePreferences.Read(native));
        Assert.Equal(new CapturePreferences(null), preferences.WithShortcut(null));
        if (display == "Ctrl+Shift+2")
            Assert.Equal(new CapturePreferences(2), preferences);
    }

    [Fact]
    public void ReservedOrAmbiguousShortcutsCannotReplaceSettings()
    {
        var previous = new CapturePreferences(3);
        previous.Save(FileName);
        Assert.Throws<InvalidDataException>(() => (previous with { CustomShortcut = "Ctrl+KeyS" }).Save(FileName));
        foreach (string invalid in new[] { "F12", "Shift+F12", "KeyA", "Shift+Digit1", "Win+KeyA",
            "Alt+Alt+Digit0", "Ctrl+Control+KeyA", "Ctrl+KeyZ+", "F0", "F25", "F01", "Ctrl+Shift+Digit2" })
            Assert.Throws<InvalidDataException>(() =>
                new CapturePreferences(null, CustomShortcut: invalid).Save(FileName));
        Assert.Equal(previous, CapturePreferences.Read(FileName));
    }

    [Theory]
    [InlineData(UpdateChannel.Stable)]
    [InlineData(UpdateChannel.Rc)]
    [InlineData(UpdateChannel.Beta)]
    [InlineData(UpdateChannel.Alpha)]
    public void ChannelIsOptionalAndSurvivesBackgroundStyleWrites(UpdateChannel channel)
    {
        var original = new CapturePreferences(3, DelaySeconds: 7) { RememberStyles = true };
        original.Save(FileName);
        Assert.DoesNotContain("updateChannel", File.ReadAllText(FileName));
        Assert.Equal(UpdateChannel.Installed, CapturePreferences.Read(FileName).UpdateChannel);
        var next = original with { UpdateChannel = channel };
        next.Save(FileName);
        Assert.Equal(next, CapturePreferences.Read(FileName));
        Assert.Throws<InvalidDataException>(() => original.SaveStyles(FileName, new() { ["Arrow"] = new(2) }));
        next.SaveStyles(FileName, new() { ["Arrow"] = new(2) });
        var read = CapturePreferences.Read(FileName);
        Assert.Equal(channel, read.UpdateChannel);
        Assert.Equal(7, read.DelaySeconds);
        Assert.Equal(3, read.ShortcutDigit);
    }

    [Theory]
    [InlineData("\"future\"")]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("{}")]
    [InlineData("[\"alpha\"]")]
    public void UnknownChannelsKeepOtherPreferencesAndFailClosed(string value)
    {
        string json = $$"""{"version":1,"updateChannel":{{value}},"theme":"dark","delaySeconds":9}""";
        File.WriteAllText(FileName, json);
        var settings = CapturePreferences.Read(FileName);
        Assert.Equal(UpdateChannel.Stable, settings.UpdateChannel);
        Assert.Equal("dark", settings.Theme);
        Assert.Equal(9, settings.DelaySeconds);
        Assert.Equal(json, File.ReadAllText(FileName));
    }

    public void Dispose() => folder.Delete(true);
}
