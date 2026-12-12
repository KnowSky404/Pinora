using System.IO;
using System.Windows.Input;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class WindowsSettingsTests
{
    [Fact]
    public void StartupRequiresMatchingInstalledProgram()
    {
        Assert.Equal("\"C:\\Native App\\Pinora.exe\" --launch-at-login",
            LoginStartup.Command(@"C:\Native App\Pinora.exe", @"C:\Native App\"));
        Assert.Null(LoginStartup.Command(@"C:\Other\Pinora.exe", @"C:\Native"));
        Assert.Null(LoginStartup.Command(@"C:\Other\Pinora.exe", null));
        Assert.Null(LoginStartup.Command(@"\\host\app\Pinora.exe", @"\\host\app"));
    }

    [Fact]
    public void SpecialShortcutKeysRoundTrip()
    {
        foreach (string code in new[] { "ArrowUp", "PageDown", "Delete", "Home", "Quote", "Slash", "Backslash",
            "Comma", "Period", "BracketRight", "Equal", "Tab", "Enter", "PrintScreen", "Backquote" })
        {
            var shortcut = CaptureShortcut.Parse("Ctrl+" + code);
            Assert.Equal(shortcut, PreferencesWindow.FromKey(ShortcutKeys.ToKey(shortcut), ModifierKeys.Control));
        }
    }

    [Fact]
    public Task ConfiguredSaveTargetsExistingFolderOnly() => StaThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var image = new Whiteboard(2, 2, false).Create();
            var preference = new CapturePreferences(OutputNameTemplate: "test", SaveDirectory: root.FullName);
            CaptureOutput.QuickSave(image, "", preference, DateTime.Today, default);
            Assert.True(File.Exists(Path.Combine(root.FullName, "test.png")));
            Assert.ThrowsAny<IOException>(() => CaptureOutput.QuickSave(image, "",
                preference with { SaveDirectory = "relative" }, DateTime.Today, default));
            Assert.Single(root.GetFiles());
        }
        finally { root.Delete(true); }
    });
}
