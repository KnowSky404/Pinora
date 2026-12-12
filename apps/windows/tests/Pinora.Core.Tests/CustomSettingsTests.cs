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

    [Fact]
    public void BothShortcutsRoundTripWithoutLegacyFolderOrCredentials()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "settings.json");
            File.WriteAllText(path, """
                {"version":1,"shortcutEnabled":true,"shortcut":"Control+ArrowUp","defaultFormat":"png",
                 "pinShortcutEnabled":true,"pinShortcut":"CommandOrControl+Shift+Digit0",
                 "quickSaveDirectory":"sensitive","apiKey":"secret"}
                """);
            var settings = CapturePreferences.Read(path, true);
            Assert.Equal("Ctrl+ArrowUp", settings.Shortcut?.ToString());
            Assert.Equal(CaptureShortcut.Digit(0), settings.PinShortcut);
            Assert.Null(settings.SaveDirectory);
            var native = Path.Combine(temp.FullName, "capture.json");
            settings.Save(native);
            Assert.DoesNotContain("secret", File.ReadAllText(native));
            Assert.Throws<InvalidDataException>(() => (settings with { PinBinding = "Ctrl+ArrowUp" }).Save(native));
            Assert.Equal(settings, CapturePreferences.Read(native));
        }
        finally { temp.Delete(true); }
    }
}
