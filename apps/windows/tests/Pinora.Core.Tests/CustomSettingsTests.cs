using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class CustomSettingsTests
{
    [Fact]
    public void DirectoryVariablesExpandOnceAndRejectBadSyntax()
    {
        string? Lookup(string name) => name == "Root" ? @"C:\$Other" : null;
        foreach (var pattern in new[] { @"%Root%\%%", @"${Root}\%%", @"$Root\%%" })
            Assert.Equal(@"C:\$Other\%", DirectoryPattern.Expand(pattern, Lookup));
        Assert.Equal(@"C:\$literal", DirectoryPattern.Expand(@"C:\$$literal", Lookup));
        foreach (var bad in new[] { "$", "$1", "%Root", "${Root", "%Missing%", "$Root$Other", "bad\0name" })
            Assert.Throws<InvalidDataException>(() => DirectoryPattern.Expand(bad, Lookup));
    }

    [Theory]
    [InlineData(@"X:\", true)]
    [InlineData("x:/demo", true)]
    [InlineData(@"%Root%\$$demo\%%", true)]
    [InlineData(@"X:demo", false)]
    [InlineData(@"\demo", false)]
    [InlineData(@"\\host\demo", false)]
    [InlineData(@"X:\demo:2026", false)]
    [InlineData(@"%Root%\$Label", false)]
    public void QuickSaveDriveSyntaxUsesExpandedValues(string pattern, bool valid)
    {
        string expanded = DirectoryPattern.Expand(pattern, name => name switch
        {
            "Root" => @"X:\demo",
            "Label" => "12:30",
            _ => null
        });
        Assert.Equal(valid, DirectoryPattern.HasValidDriveSyntax(expanded));
    }

    [Fact]
    public void BothShortcutsRoundTripWithoutLegacyFolderOrCredentials()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "settings.json");
            const string legacy = """
                {"version":1,"shortcutEnabled":true,"shortcut":"Control+ArrowUp","defaultFormat":"png",
                 "pinShortcutEnabled":true,"pinShortcut":"CommandOrControl+Shift+Digit0",
                 "quickSaveDirectory":"sensitive","apiKey":"secret"}
                """;
            File.WriteAllText(path, legacy);
            var settings = new CapturePreferences(null, PinBinding: CaptureShortcut.Parse("CommandOrControl+Shift+Digit0").Serialize())
                .WithShortcut(CaptureShortcut.Parse("Control+ArrowUp"));
            Assert.Equal("Ctrl+ArrowUp", settings.Shortcut?.ToString());
            Assert.Equal(CaptureShortcut.Digit(0), settings.PinShortcut);
            Assert.Null(settings.SaveDirectory);
            var native = Path.Combine(temp.FullName, "capture.json");
            settings.Save(native);
            Assert.DoesNotContain("secret", File.ReadAllText(native));
            Assert.Equal(legacy, File.ReadAllText(path));
            Assert.Throws<InvalidDataException>(() => (settings with { PinBinding = "Ctrl+ArrowUp" }).Save(native));
            Assert.Equal(settings, CapturePreferences.Read(native));
        }
        finally { temp.Delete(true); }
    }
}
