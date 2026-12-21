using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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

    private static ListBoxItem Select(ListBox list, string id)
    {
        var row = list.Items.Cast<ListBoxItem>().Single(item => AutomationProperties.GetAutomationId(item) == id);
        list.SelectedItem = row;
        return row;
    }

    private static IEnumerable<Button> Buttons(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Button button) yield return button;
            else foreach (var descendant in Buttons(child)) yield return descendant;
        }
    }

    private static Dictionary<string, Button> Preview(PreferencesWindow window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        return Buttons(window.ToolbarPreview)
            .Where(b => AutomationProperties.GetAutomationId(b).StartsWith("Preview", StringComparison.Ordinal))
            .ToDictionary(AutomationProperties.GetAutomationId);
    }

    private static void Enter(ListBoxItem row)
    {
        row.Focus();
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        row.RaiseEvent(key);
        Assert.True(key.Handled);
    }

    [Theory]
    [InlineData("en-US", 540)]
    [InlineData("zh-CN", 780)]
    public Task PreviewMenusAndResetAreLocalToTheSettingsDraft(string locale, int width) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        int captures = 0, saves = 0;
        var original = new CapturePreferences();
        var window = new PreferencesWindow(original, _ => saves++, startCapture: () => captures++) { Width = width };
        try
        {
            window.Show();
            window.CyclePage(false);
            Assert.True(window.CapturePage.IsSelected);
            Click(window.ToolbarLayoutChoice);
            var initial = Preview(window);
            Assert.True(window.ToolbarPage.IsSelected);
            Assert.True(window.ToolbarOrder.IsVisible);
            Assert.Equal(Ui.Chinese ? "操作栏" : "Toolbar", window.ToolbarPage.Content);
            Assert.True(window.ToolbarOrder.ActualWidth <= window.PageScroll.ViewportWidth);
            Assert.All(initial.Values, b =>
            {
                Assert.IsType<TextBlock>(b.Content);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)));
                Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(b));
            });
            Click(initial["PreviewAction-copy"]);
            Assert.False(window.ToolbarUp.IsEnabled || window.ToolbarDown.IsEnabled || window.ToolbarLevel.IsEnabled);
            Click(initial["PreviewAction-upload"]);
            Assert.True(window.ToolbarLevel.IsEnabled);
            Click(initial["PreviewAction-magnifier"]);
            Assert.Same(initial["PreviewAction-magnifier"], window.PreviewMenu.PlacementTarget);
            Assert.Equal(3, window.PreviewMenu.Items.Count);
            window.PreviewMenu.IsOpen = false;
            Enter(Select(window.ToolbarOrder, "ToolbarItem-scan"));
            var draft = Preview(window);
            Assert.DoesNotContain("PreviewAction-scan", draft.Keys);
            Click(draft["PreviewMenu-read"]);
            Assert.True(window.PreviewMenu.IsOpen);
            var item = Assert.IsType<MenuItem>(Assert.Single(window.PreviewMenu.Items.Cast<object>()));
            Assert.Equal("PreviewItem-scan", AutomationProperties.GetAutomationId(item));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.PreviewMenu.IsOpen = false;
            Assert.Equal(Ui.Chinese ? "移至一级" : "Move to primary", window.ToolbarLevel.Content);
            Click(window.ToolbarReset);
            Assert.Equal(initial.Keys.ToArray(), Preview(window).Keys.ToArray());
            window.LoupeMode.SelectedIndex = 2;
            Assert.DoesNotContain("PreviewAction-magnifier", Preview(window).Keys);
            window.ToolbarCompact.IsChecked = true;
            Click(window.ToolbarCompact);
            Click(Preview(window)["PreviewMenu-rescue"]);
            Assert.Contains(window.PreviewMenu.Items.OfType<MenuItem>(),
                i => AutomationProperties.GetAutomationId(i) == "PreviewItem-scan");
            window.PreviewMenu.IsOpen = false;
            Click(window.ToolbarLevel);
            window.Close();
            Assert.Equal(0, saves);
            Assert.Equal(0, captures);
            Assert.Equal(ToolbarLayout.Default, original.EffectiveToolbar);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData(1, "copy")]
    [InlineData(2, "apply-to-pin")]
    [InlineData(3, "copy")]
    public Task SharedContextFiltersEditorAndVisualPreview(int index, string completion) => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            window.ToolbarContext.SelectedIndex = index;
            var preview = Preview(window);
            Assert.Contains("PreviewAction-" + completion, preview.Keys);
            Assert.DoesNotContain("PreviewAction-history", preview.Keys);
            Assert.IsType<System.Windows.Shapes.Path>(preview["PreviewAction-arrow"].Content);
            Assert.Equal(preview.Keys.Select(id => id.Replace("PreviewAction-", "ToolbarItem-")),
                window.ToolbarOrder.Items.Cast<ListBoxItem>().Select(AutomationProperties.GetAutomationId));
            Click(preview["PreviewAction-arrow"]);
            Click(window.ToolbarLevel);
            Click(Preview(window)["PreviewMenu-drawing"]);
            Assert.IsType<System.Windows.Shapes.Path>(window.PreviewMenu.Items.OfType<MenuItem>().Single().Header);
            window.PreviewMenu.IsOpen = false;
            window.ToolbarContext.SelectedIndex = 0;
            Assert.Empty(window.ToolbarGroups.Items);
            Assert.DoesNotContain("PreviewMenu-drawing", Preview(window).Keys);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ExplicitSaveCommitsVisibleOrderAndPreservesOtherSettings() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        var window = new PreferencesWindow(new() { CollapseInlineStyle = true }, value => saved = value);
        try
        {
            window.Show();
            window.Delay.Text = "8";
            window.ToolbarPage.IsSelected = true;
            window.ToolbarContext.SelectedIndex = 1;
            Select(window.ToolbarOrder, "ToolbarItem-arrow");
            Click(window.ToolbarDown);
            Select(window.ToolbarOrder, "ToolbarItem-upload");
            Click(window.ToolbarUp);
            var direct = Preview(window).Keys.ToList();
            Assert.True(direct.IndexOf("PreviewAction-upload") < direct.IndexOf("PreviewAction-ocr"));
            foreach (var id in new[] { "scan", "ocr", "quick-save" })
            {
                Select(window.ToolbarOrder, "ToolbarItem-" + id);
                Click(window.ToolbarLevel);
            }
            Select(window.ToolbarGroups, "ToolbarMenu-read");
            Assert.False(window.ToolbarLevel.IsEnabled);
            Assert.False(window.ToolbarUp.IsEnabled);
            Click(window.ToolbarDown);
            Select(window.ToolbarChildren, "ToolbarItem-ocr");
            Click(window.ToolbarUp);
            Assert.Null(saved);
            Click(window.SaveButton);
            Assert.NotNull(saved);
            Assert.Equal(8, saved.DelaySeconds);
            Assert.True(saved.CollapseInlineStyle);
            var view = saved.EffectiveToolbar.Project(ToolbarSurface.Inline);
            Assert.Equal(new[] { "file", "read" }, view.Groups.Select(g => g.Id));
            Assert.Equal(new[] { "ocr", "scan" }, view.Groups[1].Children);
            Assert.Equal("rectangle", view.Primary.First(id => ToolbarRegistry.Get(id).Group == "drawing"));
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
