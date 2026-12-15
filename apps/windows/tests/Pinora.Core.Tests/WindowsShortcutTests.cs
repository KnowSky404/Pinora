using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class WindowsShortcutTests
{
    [Fact]
    public void LegacyAliasesCanonicalizeAndRemainDistinctFromDigitPresets()
    {
        var win = CaptureShortcut.Parse("Super+Control+Shift+Digit9");
        Assert.True(win.Windows);
        Assert.Null(win.Preset);
        Assert.Equal("Win+Ctrl+Shift+Digit9", win.Serialize());
        Assert.NotEqual(CaptureShortcut.Digit(9), win);
        Assert.Equal(win, CaptureShortcut.Parse(win.Serialize()));
        Assert.Equal(win, CaptureShortcut.Parse("Shift+Meta+Ctrl+Digit9"));
        Assert.Equal("Win+F8", CaptureShortcut.Parse("Windows+F8").ToString());
    }

    [Fact]
    public void RejectReservedAndEquivalentBindingsBeforeReplacingSettings()
    {
        foreach (var text in new[] { "Win+KeyL", "Win+Shift+KeyS", "Win+Super+F8", "Super+F12", "Win+Tab" })
            Assert.Throws<InvalidDataException>(() => CaptureShortcut.Parse(text));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "shortcuts.json");
            var settings = new CapturePreferences(null, CustomShortcut: "Win+Ctrl+F8", PinBinding: "Win+Alt+F8");
            settings.Save(file);
            Assert.Throws<InvalidDataException>(() => (settings with { PinBinding = "Ctrl+Super+F8" }).Save(file));
            Assert.Equal(settings, CapturePreferences.Read(file));
        }
        finally { dir.Delete(true); }
    }
}
