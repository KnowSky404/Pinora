using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ToolbarSettingsTests
{
    private static void Click(ButtonBase button)
    {
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static ListBoxItem Select(PreferencesWindow window, string id)
    {
        var row = window.ToolbarOrder.Items.Cast<ListBoxItem>().Single(item =>
            AutomationProperties.GetAutomationId(item) == id);
        window.ToolbarOrder.SelectedItem = row;
        return row;
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-CN")]
    public Task PreviewAndResetAreLocalToTheSettingsDraft(string locale) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        int captures = 0, saves = 0;
        var window = new PreferencesWindow(new(), _ => saves++, startCapture: () => captures++);
        try
        {
            window.Show();
            window.CyclePage(false);
            Assert.True(window.CapturePage.IsSelected);
            Click(window.ToolbarLayoutChoice);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(window.ToolbarPage.IsSelected);
            Assert.True(window.ToolbarOrder.IsVisible);
            Assert.Equal(Ui.Chinese ? "操作栏" : "Toolbar", window.ToolbarPage.Content);
            Assert.Equal(Ui.Chinese ? "上移" : "Move up", window.ToolbarUp.Content);
            string initial = window.ToolbarPreview.Text;
            var scan = Select(window, "ToolbarItem-scan");
            Assert.Contains(ToolbarLabels.Command("scan"), AutomationProperties.GetName(scan));
            Click(window.ToolbarLevel);
            Assert.Contains(ToolbarLabels.Group("read") + " ▾", window.ToolbarPreview.Text);
            Assert.Equal(Ui.Chinese ? "移至一级" : "Move to primary", window.ToolbarLevel.Content);
            Click(window.ToolbarLevel);
            Click(window.ToolbarReset);
            Assert.Equal(initial, window.ToolbarPreview.Text);
            window.LoupeMode.SelectedIndex = 2;
            Assert.DoesNotContain(ToolbarLabels.Command("magnifier"), window.ToolbarPreview.Text);
            window.ToolbarCompact.IsChecked = true;
            Click(window.ToolbarCompact);
            Assert.Contains(ToolbarLabels.Command("scan"), window.ToolbarPreview.Text);
            for (int index = 1; index < window.ToolbarContext.Items.Count; index++)
            {
                window.ToolbarContext.SelectedIndex = index;
                Assert.Contains(ToolbarLabels.Command("arrow"), window.ToolbarPreview.Text);
                Assert.DoesNotContain(ToolbarLabels.Command("history"), window.ToolbarPreview.Text);
            }
            window.Close();
            Assert.Equal(0, saves);
            Assert.Equal(0, captures);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task ExplicitSaveCommitsTheDraftAndPreservesOtherPages() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        var window = new PreferencesWindow(new() { CollapseInlineStyle = true }, value => saved = value);
        try
        {
            window.Show();
            window.Delay.Text = "8";
            window.ToolbarPage.IsSelected = true;
            Select(window, "ToolbarItem-arrow");
            Click(window.ToolbarDown);
            Select(window, "ToolbarItem-scan");
            Click(window.ToolbarLevel);
            Select(window, "ToolbarMenu-read");
            Assert.False(window.ToolbarLevel.IsEnabled);
            Assert.False(window.ToolbarUp.IsEnabled);
            Click(window.ToolbarDown);
            Assert.Null(saved);
            Click(window.SaveButton);
            Assert.NotNull(saved);
            Assert.Equal(8, saved.DelaySeconds);
            Assert.True(saved.CollapseInlineStyle);
            Assert.Equal(ToolbarLayout.Default.Move("arrow", 1).Toggle("scan").MoveGroup("read", 1), saved.ToolbarLayout);
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
