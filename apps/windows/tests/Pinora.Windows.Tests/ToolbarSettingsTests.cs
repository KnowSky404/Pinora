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

    private static void Enter(FrameworkElement row) => Press(row, Key.Enter);

    private static void Press(FrameworkElement row, Key code)
    {
        row.UpdateLayout();
        row.Focus();
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, code)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        row.RaiseEvent(key);
        Assert.True(key.Handled);
    }

    private static MenuItem MenuEntry(ContextMenu menu, string id)
    {
        Assert.True(menu.IsOpen);
        return menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == id);
    }

    private static void Choose(ContextMenu menu, string id)
    {
        var item = MenuEntry(menu, id);
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
    }

    private static string[] Ids(ListBox list) => list.Items.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToArray();

    private static void AssertSelected(ListBox list, string id) =>
        Assert.Equal(id, Assert.IsType<ListBoxItem>(list.SelectedItem).Tag);

    [Fact]
    public void DragScrollsOnlyAtTheTopAndBottomInsideThePage()
    {
        Assert.True(PreferencesWindow.ToolbarDragOffset(new Point(90, 5), 200, 120) < 0);
        Assert.True(PreferencesWindow.ToolbarDragOffset(new Point(90, 115), 200, 120) > 0);
        Assert.Equal(0, PreferencesWindow.ToolbarDragOffset(new Point(90, 60), 200, 120));
        Assert.Equal(0, PreferencesWindow.ToolbarDragOffset(new Point(210, 5), 200, 120));
        Assert.Equal(0, PreferencesWindow.ToolbarDragOffset(new Point(90, 125), 200, 120));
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
            Assert.Equal(Ui.Chinese ? "预览窄屏布局" : "Preview narrow toolbar", window.ToolbarCompact.Content);
            string help = AutomationProperties.GetHelpText(window.ToolbarCompact);
            Assert.Contains(Ui.CaptureMoreActions, help);
            Assert.Contains(Ui.Chinese ? "只切换预览" : "only changes the preview", help);
            Assert.Equal(help, window.ToolbarCompact.ToolTip);
            Assert.All(initial.Values, b =>
            {
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)));
                Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(b));
            });
            Assert.IsType<Grid>(initial["PreviewMenu-drawing"].Content);
            Assert.IsType<System.Windows.Shapes.Path>(initial["PreviewAction-text"].Content);
            Click(initial["PreviewAction-copy"]);
            Assert.False(window.ToolbarUp.IsEnabled || window.ToolbarDown.IsEnabled ||
                window.ToolbarDestination.IsEnabled || window.ToolbarLevel.IsEnabled);
            Click(initial["PreviewAction-magnifier"]);
            Assert.Same(initial["PreviewAction-magnifier"], window.PreviewMenu.PlacementTarget);
            Assert.Equal(3, window.PreviewMenu.Items.Count);
            window.PreviewMenu.IsOpen = false;
            Click(initial["PreviewMenu-file"]);
            Choose(window.PreviewMenu, "PreviewItem-upload");
            AssertSelected(window.ToolbarChildren, "upload");
            Assert.True(window.ToolbarLevel.IsEnabled);
            Click(initial["PreviewMenu-drawing"]);
            var ellipse = MenuEntry(window.PreviewMenu, "PreviewItem-ellipse");
            Assert.IsType<System.Windows.Shapes.Path>(ellipse.Icon);
            Assert.Equal(ToolbarLabels.Command("ellipse"), ellipse.Header);
            Choose(window.PreviewMenu, "PreviewItem-ellipse");
            AssertSelected(window.ToolbarChildren, "ellipse");
            Assert.False(window.Unsaved.IsVisible);
            Enter((ListBoxItem)window.ToolbarChildren.SelectedItem);
            Assert.True(window.Unsaved.IsVisible);
            var draft = Preview(window);
            Assert.Contains("PreviewAction-ellipse", draft.Keys);
            AssertSelected(window.ToolbarOrder, "ellipse");
            Assert.Same(window.ToolbarOrder.SelectedItem, Keyboard.FocusedElement);
            Enter((ListBoxItem)window.ToolbarOrder.SelectedItem);
            Choose(window.ToolbarDestinations, "ToolbarDestination-file");
            AssertSelected(window.ToolbarChildren, "ellipse");
            Assert.Contains(ToolbarLabels.Group("file"), window.ToolbarPosition.Text);
            Assert.DoesNotContain("PreviewAction-ellipse", Preview(window).Keys);
            Click(window.ToolbarReset);
            Assert.Equal(initial.Keys.ToArray(), Preview(window).Keys.ToArray());
            Assert.False(window.Unsaved.IsVisible);
            window.LoupeMode.SelectedIndex = 2;
            Assert.Contains("PreviewAction-magnifier", Preview(window).Keys);
            window.ToolbarCompact.IsChecked = true;
            Click(window.ToolbarCompact);
            Click(Preview(window)["PreviewMenu-rescue"]);
            Choose(window.PreviewMenu, "PreviewItem-scan");
            AssertSelected(window.ToolbarChildren, "scan");
            Click(window.ToolbarLevel);
            AssertSelected(window.ToolbarOrder, "scan");
            window.Close();
            Assert.Equal(0, saves);
            Assert.Equal(0, captures);
            Assert.Equal(ToolbarLayout.Default, original.EffectiveToolbar);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-CN")]
    public Task KeyboardVisibilityKeepsPositionsAndNeverCommitsTheDraft(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        int saves = 0;
        var window = new PreferencesWindow(new(), _ => saves++) { Width = 540, Height = 400 };
        try
        {
            window.Show();
            window.Resources["Muted"] = Brushes.Gray;
            window.ToolbarPage.IsSelected = true;
            var initial = Preview(window).Keys.ToArray();
            var order = Ids(window.ToolbarOrder);
            foreach (var id in new[] { "cancel", "copy" })
            {
                var row = Select(window.ToolbarOrder, "ToolbarItem-" + id);
                Assert.False(window.ToolbarVisibility.IsEnabled);
                Press(row, Key.Space);
                Enter(row);
                Assert.False(window.Unsaved.IsVisible);
            }
            foreach (var id in new[] { "pin", "tools-toggle", "magnifier", "output-options" })
            {
                var row = Select(window.ToolbarOrder, "ToolbarItem-" + id);
                Assert.True(window.ToolbarVisibility.IsEnabled);
                row.UpdateLayout();
                double height = row.ActualHeight;
                Press(row, Key.Space);
                var hidden = Preview(window);
                Assert.DoesNotContain("PreviewAction-" + id, hidden.Keys);
                Assert.DoesNotContain(hidden.Values, button => AutomationProperties.GetItemStatus(button).Length > 0);
                Assert.Equal(order, Ids(window.ToolbarOrder));
                Assert.Equal(id == "pin", window.ToolbarPinHint.IsVisible);
                Assert.True(window.Unsaved.IsVisible);
                AssertSelected(window.ToolbarOrder, id);
                var active = Assert.IsType<ListBoxItem>(window.ToolbarOrder.SelectedItem);
                Assert.Same(active, Keyboard.FocusedElement);
                string status = Ui.Chinese ? "已隐藏" : "Hidden";
                Assert.Equal(status, AutomationProperties.GetItemStatus(active));
                Assert.DoesNotContain(status, window.ToolbarPosition.Text);
                Assert.DoesNotContain(status, window.ToolbarPinHint.Text);
                Assert.Same(Brushes.Gray, active.Foreground);
                var line = Assert.IsType<StackPanel>(active.Content);
                var caption = Assert.IsType<TextBlock>(line.Children[1]);
                Assert.DoesNotContain(status, caption.Text);
                Assert.Contains(caption.TextDecorations, decoration => decoration.Location == TextDecorationLocation.Strikethrough);
                Assert.Equal(height, active.ActualHeight);
                Assert.True(active.IsEnabled);
                Assert.Equal(Ui.Chinese ? "显示" : "Show", window.ToolbarVisibility.Content);
                Click(window.ToolbarVisibility);
                Assert.Equal(initial, Preview(window).Keys.ToArray());
                Assert.NotSame(Brushes.Gray, ((ListBoxItem)window.ToolbarOrder.SelectedItem).Foreground);
                Assert.False(window.Unsaved.IsVisible);
            }
            Enter(window.ToolbarCompact);
            Assert.Contains("PreviewMenu-rescue", Preview(window).Keys);
            Press(Select(window.ToolbarOrder, "ToolbarItem-pin"), Key.Space);
            Assert.True(window.ToolbarPinHint.IsVisible);
            Click(Preview(window)["PreviewMenu-rescue"]);
            Assert.DoesNotContain(window.PreviewMenu.Items.OfType<MenuItem>(),
                i => AutomationProperties.GetAutomationId(i) == "PreviewItem-pin");
            window.PreviewMenu.IsOpen = false;
            Click(window.CancelButton);
            Assert.Equal(0, saves);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task HidingAMenuPreservesIndividualChildrenAndFiltersBothPreviews() => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            Preview(window);
            Select(window.ToolbarOrder, "ToolbarMenu-drawing");
            var order = Ids(window.ToolbarChildren);
            Press(Select(window.ToolbarChildren, "ToolbarItem-ellipse"), Key.Space);
            var preview = Preview(window);
            Assert.Empty(AutomationProperties.GetItemStatus(preview["PreviewMenu-drawing"]));
            Click(preview["PreviewMenu-drawing"]);
            Assert.DoesNotContain(window.PreviewMenu.Items.OfType<MenuItem>(),
                i => AutomationProperties.GetAutomationId(i) == "PreviewItem-ellipse");
            window.PreviewMenu.IsOpen = false;
            Click(window.ToolbarVisibility);
            Assert.DoesNotContain("PreviewMenu-drawing", Preview(window).Keys);
            Assert.Equal(order, Ids(window.ToolbarChildren));
            var line = Select(window.ToolbarChildren, "ToolbarItem-line");
            Assert.Equal(Ui.Chinese ? "随菜单隐藏" : "Hidden by menu", AutomationProperties.GetItemStatus(line));
            var ellipse = Select(window.ToolbarChildren, "ToolbarItem-ellipse");
            Assert.Equal(Ui.Chinese ? "本项和菜单均已隐藏" : "Item and menu hidden", AutomationProperties.GetItemStatus(ellipse));
            Enter(window.ToolbarCompact);
            var rescue = Preview(window)["PreviewMenu-rescue"];
            Assert.Empty(AutomationProperties.GetItemStatus(rescue));
            Click(rescue);
            var items = window.PreviewMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId).ToArray();
            Assert.DoesNotContain(order, id => items.Contains("PreviewItem-" + id));
            Assert.Contains("PreviewItem-arrow", items);
            window.PreviewMenu.IsOpen = false;
            Select(window.ToolbarOrder, "ToolbarMenu-drawing");
            Assert.Empty(AutomationProperties.GetItemStatus(rescue));
            Click(window.ToolbarVisibility);
            Enter(window.ToolbarCompact);
            Click(Preview(window)["PreviewMenu-drawing"]);
            Assert.Equal(order.Where(id => id != "ellipse").Select(id => "PreviewItem-" + id),
                window.PreviewMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId));
            window.PreviewMenu.IsOpen = false;
            Press(Select(window.ToolbarChildren, "ToolbarItem-ellipse"), Key.Space);
            Assert.Equal(order, Ids(window.ToolbarChildren));
            Assert.False(window.Unsaved.IsVisible);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task EmptyHiddenMenuSupportsKeyboardDropAndIndependentRestoration() => StaThread.Run(() =>
    {
        var layout = ToolbarLayout.Default.SetHidden("region", true);
        var window = new PreferencesWindow(new() { ToolbarLayout = layout }, _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            Preview(window);
            Enter(Select(window.ToolbarOrder, "ToolbarMenu-region"));
            Assert.True(window.ToolbarEmpty.IsVisible);
            Assert.Empty(window.ToolbarChildren.Items);
            Select(window.ToolbarOrder, "ToolbarItem-pin");
            window.DropEntry("region", .5);
            AssertSelected(window.ToolbarChildren, "pin");
            Assert.True(window.ToolbarPinHint.IsVisible);
            Click(window.ToolbarVisibility);
            Select(window.ToolbarOrder, "ToolbarMenu-region");
            Click(window.ToolbarVisibility);
            Assert.DoesNotContain("PreviewMenu-region", Preview(window).Keys);
            var group = Assert.IsType<ListBoxItem>(window.ToolbarOrder.SelectedItem);
            Assert.Equal(Ui.Chinese ? "子项均已隐藏" : "All items hidden", AutomationProperties.GetItemStatus(group));
            Assert.DoesNotContain(AutomationProperties.GetItemStatus(group), window.ToolbarPosition.Text);
            Press(Select(window.ToolbarChildren, "ToolbarItem-pin"), Key.Space);
            Assert.False(window.ToolbarPinHint.IsVisible);
            Click(Preview(window)["PreviewMenu-region"]);
            Assert.Equal(ToolbarLabels.Command("pin"), MenuEntry(window.PreviewMenu, "PreviewItem-pin").Header);
            window.PreviewMenu.IsOpen = false;
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task OnlyRequiredCommandsRemainWhenAllOtherEntriesAreHidden() => StaThread.Run(() =>
    {
        var layout = ToolbarLayout.Default;
        foreach (string id in ToolbarRegistry.Commands.Select(c => c.Id).Concat(ToolbarRegistry.Groups))
            if (ToolbarRegistry.CanHide(id)) layout = layout.SetHidden(id, true);
        var window = new PreferencesWindow(new() { ToolbarLayout = layout }, _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            Assert.False(window.SaveButton.IsDefault);
            string[] required = ["PreviewAction-cancel", "PreviewAction-copy"];
            Assert.Equal(required, Preview(window).Keys);
            Assert.Equal(layout.Project(includeHidden: true).Row, Ids(window.ToolbarOrder));
            Enter(window.ToolbarCompact);
            Assert.Equal(required, Preview(window).Keys);
            Assert.False(window.Unsaved.IsVisible);
            window.OutputPage.IsSelected = true;
            Assert.True(window.SaveButton.IsDefault);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task VisibilityRequiresExplicitSaveAndResetCanBeCancelled() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        var window = new PreferencesWindow(new(), value => saved = value);
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            Preview(window);
            Select(window.ToolbarOrder, "ToolbarMenu-read");
            Select(window.ToolbarChildren, "ToolbarItem-scan");
            Click(window.ToolbarVisibility);
            Select(window.ToolbarOrder, "ToolbarMenu-read");
            Click(window.ToolbarVisibility);
            Select(window.ToolbarOrder, "ToolbarItem-output-options");
            Click(window.ToolbarVisibility);
            Assert.Null(saved);
            Click(window.SaveButton);
            Assert.NotNull(saved);
            Assert.Equal(ToolbarLayout.Default.SetHidden("scan", true).SetHidden("read", true)
                .SetHidden("output-options", true), saved.EffectiveToolbar);
        }
        finally { if (window.IsVisible) window.Close(); }

        var reopened = new PreferencesWindow(saved, _ => throw new InvalidOperationException());
        try
        {
            reopened.Show();
            reopened.ToolbarPage.IsSelected = true;
            var projected = Preview(reopened);
            Assert.DoesNotContain("PreviewMenu-read", projected.Keys);
            Assert.DoesNotContain("PreviewAction-output-options", projected.Keys);
            Assert.False(reopened.Unsaved.IsVisible);
            Click(reopened.ToolbarReset);
            var reset = Preview(reopened);
            Assert.Contains("PreviewMenu-read", reset.Keys);
            Assert.Contains("PreviewAction-output-options", reset.Keys);
            Assert.True(reopened.Unsaved.IsVisible);
            Click(reopened.CancelButton);
            Assert.True(saved.EffectiveToolbar.IsHidden("scan"));
        }
        finally { if (reopened.IsVisible) reopened.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task DisabledCommandsExplainWhyAndCompactMenuFindsVisibleItems(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var window = new PreferencesWindow(new(), _ => Assert.Fail("Unexpected save")) { Width = 540, Height = 360 };
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            Preview(window);
            var order = Ids(window.ToolbarOrder);
            Select(window.ToolbarOrder, "ToolbarItem-copy");
            foreach (var button in new[] { window.ToolbarUp, window.ToolbarDown, window.ToolbarDestination,
                window.ToolbarLevel, window.ToolbarVisibility })
            {
                Assert.False(button.IsEnabled);
                Assert.True(ToolTipService.GetShowOnDisabled(button));
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(button)));
                Assert.Equal(button.ToolTip, AutomationProperties.GetHelpText(button));
            }
            Assert.Contains(Ui.Chinese ? "固定" : "fixed", AutomationProperties.GetHelpText(window.ToolbarUp));
            Select(window.ToolbarOrder, "ToolbarMenu-file");
            Assert.Contains(Ui.Chinese ? "菜单" : "nested", AutomationProperties.GetHelpText(window.ToolbarDestination));
            Select(window.ToolbarChildren, "ToolbarItem-quick-save");
            Enter(window.ToolbarCompact);
            var compact = Preview(window);
            Select(window.ToolbarOrder, "ToolbarMenu-drawing");
            Click(compact["PreviewMenu-rescue"]);
            var child = Assert.Single(window.PreviewMenu.Items.OfType<MenuItem>(),
                item => !string.IsNullOrEmpty(AutomationProperties.GetItemStatus(item)));
            Assert.Contains((string)child.Header, window.ToolbarHint.Text);
            window.PreviewMenu.IsOpen = false;
            Select(window.ToolbarOrder, "ToolbarMenu-file");
            Select(window.ToolbarChildren, "ToolbarItem-quick-save");
            Assert.Contains(Ui.CaptureMoreActions, window.ToolbarHint.Text);
            Assert.Contains(ToolbarLabels.Command("quick-save"), window.ToolbarHint.Text);
            Click(compact["PreviewMenu-rescue"]);
            var match = MenuEntry(window.PreviewMenu, "PreviewItem-quick-save");
            Assert.NotEmpty(AutomationProperties.GetItemStatus(match));
            Choose(window.PreviewMenu, "PreviewItem-quick-save");
            AssertSelected(window.ToolbarChildren, "quick-save");
            Press((ListBoxItem)window.ToolbarChildren.SelectedItem, Key.Space);
            Assert.DoesNotContain(Ui.CaptureMoreActions, window.ToolbarHint.Text);
            Assert.Contains(Ui.Chinese ? "删除线" : "Strikethrough", window.ToolbarOrderHint.Text);
            Press((ListBoxItem)window.ToolbarChildren.SelectedItem, Key.Space);
            Assert.Contains(Ui.CaptureMoreActions, window.ToolbarHint.Text);
            Enter(window.ToolbarCompact);
            Assert.DoesNotContain(Ui.CaptureMoreActions, window.ToolbarHint.Text);
            Assert.Equal(order, Ids(window.ToolbarOrder));
            Assert.False(window.Unsaved.IsVisible);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task GlobalPreviewMatchesFullAndCompactProjections() => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            var preview = Preview(window);
            var full = ToolbarLayout.Default.Project();
            Assert.Equal(full.Row, Ids(window.ToolbarOrder));
            Assert.Equal(new[] { "cancel", "tools-toggle", "magnifier", "output-options", "copy" }, full.Fixed);
            Assert.Equal(ToolbarLabels.Command("pin"), AutomationProperties.GetName(preview["PreviewAction-pin"]));
            Assert.DoesNotContain("PreviewAction-apply-to-pin", preview.Keys);
            Assert.Contains("history", full.Groups.SelectMany(group => group.Children));
            Assert.Equal(full.Row.Select(id => (ToolbarRegistry.Groups.Contains(id) ? "PreviewMenu-" : "PreviewAction-") + id),
                preview.Keys);
            foreach (var group in full.Groups)
            {
                Click(preview["PreviewMenu-" + group.Id]);
                Assert.Equal(group.Children, Ids(window.ToolbarChildren));
                Assert.Equal(group.Children.Select(id => "PreviewItem-" + id),
                    window.PreviewMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId));
                window.PreviewMenu.IsOpen = false;
            }
            window.ToolbarCompact.IsChecked = true;
            Click(window.ToolbarCompact);
            var compact = Preview(window);
            Assert.Equal(full.Fixed.Count + 1, compact.Count);
            Assert.Equal(full.Row, Ids(window.ToolbarOrder));
            Click(compact["PreviewMenu-rescue"]);
            Assert.Equal(ToolbarLayout.Default.Project(compact: true).Groups
                    .SelectMany(g => g.Children).Select(id => "PreviewItem-" + id),
                window.PreviewMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId));
            Choose(window.PreviewMenu, "PreviewItem-text");
            AssertSelected(window.ToolbarOrder, "text");
            Assert.False(window.Unsaved.IsVisible);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task EmptyMenusAcceptCommandsFromEitherLevelAndHideAgain() => StaThread.Run(() =>
    {
        var layout = ToolbarLayout.Default.Place("ocr", null).Place("scan", null);
        var window = new PreferencesWindow(new() { ToolbarLayout = layout }, _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            var preview = Preview(window);
            Assert.DoesNotContain("PreviewMenu-read", preview.Keys);
            Click(preview["PreviewMenu-drawing"]);
            Choose(window.PreviewMenu, "PreviewItem-ellipse");
            Click(window.ToolbarDestination);
            Assert.Equal(ToolbarRegistry.Groups.Count, window.ToolbarDestinations.Items.Count);
            Assert.False(MenuEntry(window.ToolbarDestinations, "ToolbarDestination-drawing").IsEnabled);
            Choose(window.ToolbarDestinations, "ToolbarDestination-read");
            Assert.Equal(new[] { "ellipse" }, Ids(window.ToolbarChildren));
            Click(Preview(window)["PreviewAction-scan"]);
            Assert.True(window.ToolbarEmpty.IsVisible);
            Click(window.ToolbarDestination);
            Choose(window.ToolbarDestinations, "ToolbarDestination-read");
            Assert.Equal(new[] { "ellipse", "scan" }, Ids(window.ToolbarChildren));
            Click(window.ToolbarUp);
            Assert.Equal(new[] { "scan", "ellipse" }, Ids(window.ToolbarChildren));
            Click(window.ToolbarLevel);
            Enter(Select(window.ToolbarOrder, "ToolbarMenu-read"));
            AssertSelected(window.ToolbarChildren, "ellipse");
            Click(window.ToolbarLevel);
            Assert.DoesNotContain("PreviewMenu-read", Preview(window).Keys);
            Click(window.ToolbarReset);
            Assert.Contains("PreviewMenu-read", Preview(window).Keys);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task DropInsertsBesideMenusOrIntoThemAndKeepsFixedSlots() => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.ToolbarPage.IsSelected = true;
            Preview(window);
            Select(window.ToolbarOrder, "ToolbarMenu-drawing");
            window.DropEntry("undo", .1);
            Assert.True(window.Unsaved.IsVisible);
            Assert.Equal("drawing", Ids(window.ToolbarOrder)[2]);
            Select(window.ToolbarChildren, "ToolbarItem-ellipse");
            window.DropEntry("annotate", .9);
            Assert.Equal("ellipse", Ids(window.ToolbarChildren)[^1]);
            window.DropEntry("file", .5);
            Assert.Equal("ellipse", Ids(window.ToolbarChildren)[^1]);
            window.DropEntry("drawing", .9);
            Assert.Equal("ellipse", Ids(window.ToolbarOrder)[3]);
            var before = Ids(window.ToolbarOrder);
            window.DropEntry("copy", .9);
            Assert.Equal(before, Ids(window.ToolbarOrder));
            window.DropEntry("read", .5);
            AssertSelected(window.ToolbarChildren, "ellipse");
            Select(window.ToolbarOrder, "ToolbarMenu-more");
            Select(window.ToolbarChildren, "ToolbarItem-history");
            Click(window.ToolbarDestination);
            Choose(window.ToolbarDestinations, "ToolbarDestination-region");
            Assert.Equal(new[] { "history" }, Ids(window.ToolbarChildren));
            window.DropEntry("region", .1);
            Assert.DoesNotContain("region", Ids(window.ToolbarOrder));
            AssertSelected(window.ToolbarOrder, "history");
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
            Preview(window);
            Select(window.ToolbarOrder, "ToolbarMenu-drawing");
            Click(window.ToolbarDown);
            AssertSelected(window.ToolbarOrder, "drawing");
            Select(window.ToolbarChildren, "ToolbarItem-ellipse");
            Click(window.ToolbarDestination);
            Choose(window.ToolbarDestinations, "ToolbarDestination-file");
            Click(window.ToolbarUp);
            var preview = Preview(window);
            AssertSelected(window.ToolbarChildren, "ellipse");
            Assert.Equal(new[] { "save", "quick-save", "ellipse", "upload" }, Ids(window.ToolbarChildren));
            Assert.True(preview.Keys.ToList().IndexOf("PreviewAction-text") < preview.Keys.ToList().IndexOf("PreviewMenu-drawing"));
            Assert.Null(saved);
            Click(window.SaveButton);
            Assert.NotNull(saved);
            Assert.Equal(8, saved.DelaySeconds);
            Assert.True(saved.CollapseInlineStyle);
            var view = saved.EffectiveToolbar.Project();
            Assert.Equal(new[] { "save", "quick-save", "ellipse", "upload" }, view.Groups.Single(g => g.Id == "file").Children);
            Assert.DoesNotContain("ellipse", view.Groups.Single(g => g.Id == "drawing").Children);
            Assert.True(view.Row.ToList().IndexOf("text") < view.Row.ToList().IndexOf("drawing"));
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
