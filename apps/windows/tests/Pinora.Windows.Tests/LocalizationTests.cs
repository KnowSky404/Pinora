using System.Globalization;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class LocalizationTests
{
    [Theory]
    [InlineData(null, "zh-CN", true)]
    [InlineData(null, "zh-Hant", true)]
    [InlineData(null, "fr-FR", false)]
    [InlineData("zh-CN", "en-US", true)]
    [InlineData("en-US", "zh-CN", false)]
    public void LanguageUsesWindowsUnlessOverridden(string? language, string locale, bool expected) =>
        Assert.Equal(expected, Ui.IsChinese(language, CultureInfo.GetCultureInfo(locale)));

    [Fact]
    public Task SettingsNavigationAndToolLabelsInChinese() => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        if (!Ui.Chinese) return; // Respect an explicit English override on developer machines.
        var window = new PreferencesWindow(new CapturePreferences(), _ => { });
        try
        {
            window.Show();
            Assert.Equal(Pinora.Platform.Windows.ShellIdentity.Preview ? "Pinora 预览版 · 截图设置" : "Pinora · 截图设置", window.Title);
            Assert.Equal("录制…", window.Record.Content);
            Assert.True(window.Shortcut.IsVisible);
            Assert.False(window.Format.IsVisible);
            window.CapturePage.IsSelected = true;
            window.UpdateLayout();
            Assert.True(window.Delay.IsVisible);
            Assert.True(window.Smart.IsVisible);
            Assert.False(window.Shortcut.IsVisible);
            window.OutputPage.IsSelected = true;
            window.UpdateLayout();
            Assert.True(window.Format.IsVisible);
            Assert.False(window.Shortcut.IsVisible);
            window.SystemPage.IsSelected = true;
            window.UpdateLayout();
            Assert.True(window.StartupToggle.IsVisible);
            Assert.Equal("箭头", Ui.Choice(nameof(MarkTool.Arrow)));
            Assert.Equal("虚线", Ui.Choice(nameof(LinePattern.Dashed)));
            Assert.Equal("简体中文", Ui.Choice("Simplified Chinese"));
            Assert.Equal("Ctrl+Shift+9", Ui.Choice("Ctrl+Shift+9"));
        }
        finally { window.Close(); }
    });
}
