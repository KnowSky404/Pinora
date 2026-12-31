using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class CaptureGuideTests
{
    [Fact]
    public Task StartCapturePrecedesShortcutWithoutSavingOrTakingInitialFocus() => StaThread.Run(() =>
    {
        int captures = 0, saves = 0;
        var slots = new LoadSlots();
        var window = new PreferencesWindow(new(ShortcutDigit: 9), _ => saves++, _ => LoginStartupState.Off,
            startCapture: () => captures++, remoteSlots: slots) { Width = 540, Height = 360 };
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(window.CaptureNow.IsKeyboardFocusWithin);
            Assert.False(window.CaptureNow.IsDefault);
            Assert.True(window.SaveButton.IsDefault);
            Assert.Equal(0, captures);

            Assert.True(window.CaptureNow.Focus());
            Assert.True(window.CaptureNow.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Same(window.Shortcut, Keyboard.FocusedElement);
            window.Shortcut.SelectedItem = CaptureShortcut.Digit(6);
            Assert.True(window.Shortcut.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            Assert.Same(window.CaptureNow, Keyboard.FocusedElement);
            Assert.Equal(0, captures);

            window.CaptureNow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, captures);
            Assert.True(window.Unsaved.IsVisible);
            Assert.Equal(CaptureShortcut.Digit(6), window.Shortcut.SelectedItem);
            Assert.Equal(0, saves);
            Assert.Empty(slots.Writes);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", true, false)]
    [InlineData("en-US", false, true)]
    [InlineData("zh-CN", false, false)]
    [InlineData("en-US", true, true)]
    public Task ReadingGuideProtectsTheDraftAndUsesSavedBindings(string language, bool edit, bool doubleClick) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var saved = new CapturePreferences(null, DelaySeconds: 5) { EditOnDone = edit, DoubleClickCopy = doubleClick };
            var window = new PreferencesWindow(saved, _ => Assert.Fail(), _ => LoginStartupState.Off,
                startCapture: () => Assert.Fail(), remoteSlots: new LoadSlots())
            {
                Width = 540, Height = 360
            };
            try
            {
                window.Show();
                window.UpdateLayout();
                var guide = window.CaptureGuide;
                Assert.False(guide.IsExpanded);
                Assert.Contains("Backspace", window.CaptureSteps.Text);
                Assert.Contains(" C ", window.CaptureSteps.Text);
                Assert.Contains("E ", window.CaptureSteps.Text);
                Assert.DoesNotContain("Ctrl+Shift+9", window.CaptureSteps.Text);
                Assert.Contains(Ui.CancelCapture, window.CaptureScope.Text);
                var peer = UIElementAutomationPeer.CreatePeerForElement(guide);
                Assert.Equal(Ui.Chinese ? "截图与标注快捷键" : "Capture and annotation shortcuts", peer.GetName());
                var toggle = Descendants<ToggleButton>(guide).First();
                Assert.InRange(toggle.ActualWidth, guide.ActualWidth - 4, guide.ActualWidth);
                Assert.True(toggle.Focus());
                Press(toggle, Key.Enter);
                window.UpdateLayout();
                Assert.True(guide.IsExpanded && window.SelectionKeys.IsVisible && window.CanvasKeys.IsVisible);
                Assert.False(window.GuideWarning.IsVisible);
                Assert.False(window.Unsaved.IsVisible);

                var active = window.SelectionKeys.Items.Cast<PreferencesWindow.GuideRow>().ToArray();
                Assert.Equal(edit ? (Ui.Chinese ? "开始标注" : "Start annotating") : (Ui.Chinese ? "复制截图" : "Copy the capture"),
                    active.Single(row => row.Gesture == "Enter").Action);
                Assert.Equal(!doubleClick, active.Single(row => row.Gesture == (Ui.Chinese ? "双击选区" : "Double-click"))
                    .Action.Contains(Ui.Chinese ? "已关闭" : "is off", StringComparison.Ordinal));
                Assert.Contains(active, row => row.Gesture == "Ctrl+A");
                Assert.Contains(active, row => row.Gesture == "D");
                Assert.Contains(active, row => row.Gesture == "P");
                Assert.Contains(active, row => row.Gesture == "S");
                var canvas = window.CanvasKeys.Items.Cast<PreferencesWindow.GuideRow>().Select(row => row.Gesture);
                Assert.Equal(new[] { "V", Ui.Chinese ? "空格" : "Space", "Ctrl+Z", "Ctrl+S", "Ctrl+T", "Ctrl+C" }, canvas);
                Assert.Same(window.CanvasTitle, AutomationProperties.GetLabeledBy(window.CanvasKeys));
                Assert.Same(window.SelectionTitle, AutomationProperties.GetLabeledBy(window.SelectionKeys));
                foreach (var palette in Appearance.Palette(false).Keys)
                    window.Resources[palette] = Appearance.ContrastBrush(palette);
                window.UpdateLayout();
                Assert.Same(SystemColors.WindowTextBrush, window.CanvasTitle.Foreground);
                Assert.All(Descendants<TextBlock>(window.CanvasKeys), label =>
                {
                    Assert.True(label.ActualWidth > 0);
                    Assert.True(label.TranslatePoint(new Point(label.ActualWidth, 0), guide).X <= guide.ActualWidth + 1);
                });
                var last = (FrameworkElement)window.CanvasKeys.ItemContainerGenerator.ContainerFromIndex(5);
                last.BringIntoView();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.InRange(last.TranslatePoint(new Point(), window.PageScroll).Y, -1, window.PageScroll.ViewportHeight - 1);

                window.CapturePage.IsSelected = true;
                window.EditDone.IsChecked = !edit;
                window.DoubleCopy.IsChecked = !doubleClick;
                window.KeysPage.IsSelected = true;
                window.UpdateLayout();
                Assert.Equal(active, window.SelectionKeys.Items.Cast<PreferencesWindow.GuideRow>());
                Assert.True(window.Unsaved.IsVisible);
                Press(toggle, Key.Escape);
                Assert.True(window.IsVisible && window.Unsaved.IsVisible);
                Assert.False(guide.IsExpanded);
                Assert.Equal(!edit, window.EditDone.IsChecked);
                Assert.Equal(!doubleClick, window.DoubleCopy.IsChecked);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task OnlyMatchingSavedGlobalKeysAreFlagged(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var saved = new CapturePreferences(null, CustomShortcut: "Control+KeyA", PinBinding: "Ctrl+KeyC");
        var window = new PreferencesWindow(saved, _ => Assert.Fail(), _ => LoginStartupState.Off,
            remoteSlots: new LoadSlots());
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Equal(Visibility.Collapsed, window.CaptureNow.Visibility);
            Assert.Equal(Visibility.Collapsed, window.CaptureScope.Visibility);
            Assert.True(window.Shortcut.Focus());
            var toggle = Descendants<ToggleButton>(window.CaptureGuide).First();
            Assert.True(toggle.Focus());
            Press(toggle, Key.Enter);
            window.UpdateLayout();
            Assert.True(window.CaptureGuide.IsExpanded);
            Assert.True(window.GuideWarning.IsVisible);
            Assert.Contains("Ctrl+A", window.GuideWarning.Text);
            Assert.Contains("Ctrl+C", window.GuideWarning.Text);
            Assert.Contains(Ui.Chinese ? "全局" : "global", window.GuideWarning.Text);
            Assert.DoesNotContain("Ctrl+T", window.GuideWarning.Text);
            Assert.False(window.Unsaved.IsVisible);
            window.Defaults.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(window.Unsaved.IsVisible);
            Assert.Contains("Ctrl+C", window.GuideWarning.Text);
        }
        finally { window.Close(); }
    });

    private static void Press(UIElement element, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(element)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        element.RaiseEvent(e);
        Assert.True(e.Handled);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }
}
