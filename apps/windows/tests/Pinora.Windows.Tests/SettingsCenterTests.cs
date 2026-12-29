using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class SettingsCenterTests
{
    internal static void WaitForServices(PreferencesWindow window) =>
        StaThread.Until(() => window.ProxyPanel.Children.Count == 1);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Theory]
    [InlineData(360)]
    [InlineData(610)]
    public Task SidebarSelectionAndKeyboardFocusHaveSeparateVisuals(int height) => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException()) { Height = height };
        try
        {
            window.Resources["Selected"] = Brushes.Honeydew;
            window.Resources["Emphasis"] = Brushes.DarkGreen;
            window.Show();
            window.CyclePage(false);
            window.CyclePage(false);
            window.UpdateLayout();

            var page = window.ToolbarPage;
            Assert.True(page.IsSelected);
            Assert.Same(page, Keyboard.FocusedElement);
            var row = Assert.IsType<Border>(page.Template.FindName("Row", page));
            var indicator = Assert.IsType<Border>(page.Template.FindName("Indicator", page));
            Assert.Same(Brushes.Honeydew, row.Background);
            Assert.Equal(new Thickness(0), row.BorderThickness);
            Assert.True(row.CornerRadius.TopLeft > 0);
            Assert.InRange(row.ActualHeight, 20, 37);
            Assert.True(indicator.IsVisible);
            Point inset = indicator.TranslatePoint(new Point(), row);
            Assert.True(inset.X >= 6 && inset.Y >= 2);
            Assert.InRange(Math.Abs((row.ActualHeight - indicator.ActualHeight) / 2 - inset.Y), 0, 1);

            // Exercise the keyboard-only adorner template without synthesizing device input.
            var focus = new Control { Style = page.FocusVisualStyle };
            focus.Resources["Muted"] = Appearance.ContrastBrush("Muted");
            focus.ApplyTemplate();
            var ring = Assert.IsType<Border>(VisualTreeHelper.GetChild(focus, 0));
            Assert.Same(SystemColors.WindowTextBrush, ring.BorderBrush);
            Assert.Equal(row.CornerRadius, ring.CornerRadius);
            Assert.Equal(new Thickness(1), ring.BorderThickness);
            Assert.False(ring.IsHitTestVisible);

            window.Resources["Emphasis"] = Appearance.ContrastBrush("Emphasis");
            Assert.Same(SystemColors.WindowTextBrush, indicator.Background);
            window.CyclePage(true);
            Assert.False(indicator.IsVisible);
            Assert.True(window.CapturePage.IsSelected);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task ShortSettingsUseOnlyThePageScrollbar(string language) => StaThread.Run(() =>
    {
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException(), _ => LoginStartupState.Off,
            remoteSlots: new RemoteSettingsDraftTests.MemorySlots()) { Width = 540, Height = 360 };
        try
        {
            window.Show();
            window.AdvancedLoupe.IsExpanded = true;
            foreach (ListBoxItem page in window.Navigation.Items)
            {
                page.IsSelected = true;
                if (page == window.ServicesPage) WaitForServices(window);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                Assert.True(page.IsVisible);
                Assert.DoesNotContain(Descendants<ScrollViewer>(window), viewer => viewer != window.PageScroll &&
                    viewer.IsVisible && viewer.ComputedVerticalScrollBarVisibility == Visibility.Visible);
            }

            window.ToolbarPage.IsSelected = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var scroll = window.PageScroll;
            Assert.True(scroll.ScrollableHeight > 0);
            Assert.Equal(Visibility.Visible, scroll.ComputedVerticalScrollBarVisibility);
            Assert.Empty(Descendants<ScrollViewer>(window.ToolbarOrder));
            Assert.Empty(Descendants<ScrollViewer>(window.ToolbarChildren));
            foreach (var target in new FrameworkElement[] { window.ToolbarPreview, window.ToolbarOrder, window.ToolbarChildren })
            {
                scroll.ScrollToTop();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(target.IsVisible);
                target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.MouseWheelEvent });
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(scroll.VerticalOffset > 0);
            }
            window.ToolbarReset.BringIntoView();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            double top = window.ToolbarReset.TranslatePoint(new Point(), scroll).Y;
            Assert.InRange(top, 0, scroll.ViewportHeight - window.ToolbarReset.ActualHeight + 1);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task NarrowSettingsDistinguishProfilesFromUnsavedEdits(string language) => StaThread.Run(() =>
    {
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
        int saves = 0;
        var window = new PreferencesWindow(new(), _ => saves++, remoteSlots: new RemoteSettingsDraftTests.MemorySlots()) { Width = 540, Height = 400 };
        try
        {
            window.Show();
            Assert.False(window.Unsaved.IsVisible);
            window.OutputPage.IsSelected = true;
            window.CyclePage(false);
            Assert.True(window.ServicesPage.IsSelected);
            WaitForServices(window);
            window.UpdateLayout();
            Assert.True(window.ServiceScope.IsVisible);
            Assert.Contains(Ui.Chinese ? "立即生效" : "immediately", window.ServiceScope.Text);
            foreach (var (button, kind) in new[] { (window.OcrProfile, ServiceKind.RemoteOcr),
                         (window.TranslationProfile, ServiceKind.RemoteTranslation), (window.UploadProfile, ServiceKind.MicroBin) })
            {
                Assert.True(button.IsVisible);
                Assert.True(button.ActualWidth <= window.PageScroll.ViewportWidth);
                var inspect = window.Dispatcher.InvokeAsync(() =>
                {
                    var editor = window.OwnedWindows.OfType<RemoteProfileSettingsWindow>().Single();
                    try
                    {
                        Assert.Equal("Profile-" + kind, AutomationProperties.GetAutomationId(editor));
                        Assert.Contains(Descendants<Button>(editor), b => b.IsCancel && Equals(b.Content, Ui.Close));
                        var fields = Descendants<TextBox>(editor).Where(box => box.IsVisible).ToArray();
                        Assert.Equal(2, fields.Length);
                        Assert.All(fields, box => Assert.Empty(box.Text));
                    }
                    finally { editor.Close(); }
                }, DispatcherPriority.ApplicationIdle);
                Click(button);
                Assert.True(inspect.Task.IsCompleted);
                inspect.Task.GetAwaiter().GetResult();
                Assert.False(window.Unsaved.IsVisible);
            }

            window.CapturePage.IsSelected = true;
            window.Delay.Text = "7";
            Assert.True(window.Unsaved.IsVisible);
            window.ServicesPage.IsSelected = true;
            Assert.True(window.Unsaved.IsVisible);
            Click(window.CancelButton);
            Assert.False(window.IsVisible);
            Assert.Equal(0, saves);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task DraftIndicatorClearsOnRevertAndStaysOnSaveFailure() => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new System.IO.IOException());
        try
        {
            window.Show();
            window.CapturePage.IsSelected = true;
            window.AdvancedLoupe.IsExpanded = true;
            window.UpdateLayout();
            Assert.False(window.Unsaved.IsVisible);
            window.LoupeMode.SelectedIndex = 1;
            Assert.True(window.Unsaved.IsVisible);
            window.LoupeMode.SelectedIndex = 0;
            Assert.False(window.Unsaved.IsVisible);
            window.LoupeScale.Value = 17;
            Assert.True(window.Unsaved.IsVisible);
            Click(window.LoupeDefaults);
            Assert.False(window.Unsaved.IsVisible);
            var originalColor = window.SelectionColorBox.Text;
            window.SelectionColorBox.Text = "#102030";
            Assert.True(window.Unsaved.IsVisible);
            window.SelectionColorBox.Text = originalColor;
            Assert.False(window.Unsaved.IsVisible);
            window.Delay.Text = "99";
            Click(window.SaveButton);
            Assert.True(window.Unsaved.IsVisible);
            window.Delay.Text = "0";
            Assert.False(window.Unsaved.IsVisible);
            window.StylesPage.IsSelected = true;
            Click(window.ColorDown);
            Assert.True(window.Unsaved.IsVisible);
            Click(window.ColorUp);
            Assert.False(window.Unsaved.IsVisible);
            window.ShowOptions.IsChecked = false;
            Click(window.SaveButton);
            Assert.True(window.IsVisible);
            Assert.True(window.Unsaved.IsVisible);
            Assert.Equal(Ui.UnableToSaveCheckPermissionsAnd, window.NoticeText.Text);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task ToolDetailsFollowTheNewPreferenceAndPreserveRollbackData(bool expand, bool legacy) => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        var prefs = new CapturePreferences { AutoExpandTools = expand, ShowToolOptions = legacy };
        var window = new PreferencesWindow(prefs, value => saved = value);
        try
        {
            window.Show();
            window.StylesPage.IsSelected = true;
            Assert.Equal(expand, window.ShowOptions.IsChecked);
            Assert.False(window.Unsaved.IsVisible);
            Click(window.ResetStylesButton);
            Assert.True(window.ShowOptions.IsChecked);
            Assert.Equal(!expand, window.Unsaved.IsVisible);
            window.ShowOptions.IsChecked = !expand;
            Assert.True(window.Unsaved.IsVisible);
            Click(window.SaveButton);
            Assert.NotNull(saved);
            Assert.Equal(!expand, saved.AutoExpandTools);
            Assert.Equal(legacy, saved.ShowToolOptions);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task AboutIsLastAndPreservesTheOpenDraft() => StaThread.Run(() =>
    {
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException());
        try
        {
            window.Show();
            window.Delay.Text = "17";
            using var tray = new TrayIcon(() => { }, () => { }, 0, about: window.ShowAbout);
            var command = tray.Menu.Items.Cast<System.Windows.Forms.ToolStripItem>()
                .Single(item => item.AccessibleName == Ui.About);
            command.PerformClick();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Same(window.AboutPage, window.Navigation.Items[^1]);
            Assert.True(window.AboutPage.IsSelected);
            Assert.StartsWith(Ui.VersionLabel, window.ProductVersion.Text);
            Assert.Equal("17", window.Delay.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SettingsCaptureKeepsTheOpenDraft() => StaThread.Run(() =>
    {
        int captures = 0;
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException(),
            startCapture: () => captures++);
        try
        {
            window.Show();
            window.Delay.Text = "17";
            window.KeysPage.IsSelected = true;
            window.UpdateLayout();
            Assert.True(window.CaptureNow.IsVisible);
            Assert.Equal("SettingsStartCapture", AutomationProperties.GetAutomationId(window.CaptureNow));
            Click(window.CaptureNow);
            Assert.Equal(1, captures);
            Assert.Equal("17", window.Delay.Text);
        }
        finally { window.Close(); }
    });

    private static void WaitForCheck(PreferencesWindow window, Func<bool>? ready = null) =>
        StaThread.Until(ready ?? (() => window.CheckUpdate.IsEnabled));

    [Theory]
    [InlineData(ProxyMode.Http, "HTTP", "")]
    [InlineData(ProxyMode.Socks5, "SOCKS5", "")]
    [InlineData(ProxyMode.Https, "HTTPS", "")]
    [InlineData(ProxyMode.Https, "HTTPS", "synthetic-account")]
    public Task AboutReadsOnlyNetworkMetadataAndChecksTheDisplayedRouteOnDemand(ProxyMode mode, string protocol, string user) => StaThread.Run(() =>
    {
        int serviceReads = 0;
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailRead = slot => slot is not (RemoteSlot.Pending or RemoteSlot.Proxy) && Interlocked.Increment(ref serviceReads) > 0
        };
        var proxy = new RemoteProxy(mode, "private.invalid", 1234, Updates: ProxyOverride.Inherit, User: user);
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);
        RemoteProxy? actual = null;
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots,
            checkRelease: (_, _, route, _) =>
            {
                actual = route;
                return Task.FromResult<ReleaseCheck.Match?>(null);
            });
        try
        {
            window.Show();
            window.ShowAbout();
            WaitForCheck(window);
            Assert.Null(actual);
            Assert.Contains("api.github.com", window.UpdateConnection.Text);
            Assert.Contains(protocol, window.UpdateConnection.Text);
            Assert.Equal(user.Length > 0, window.UpdateConnection.Text.Contains("Basic"));
            Assert.DoesNotContain("synthetic-account", window.UpdateConnection.Text);
            Assert.DoesNotContain(proxy.Host, window.UpdateConnection.Text);
            Assert.Equal(window.UpdateConnection.Text, AutomationProperties.GetHelpText(window.CheckUpdate));
            Click(window.CheckUpdate);
            WaitForCheck(window);
            Assert.Equal(proxy, actual);
            Assert.Equal(0, serviceReads);
            Assert.Single(slots.Values);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InterruptedSaveBlocksBeforeDispatchAndSuppressesLateResults(bool during) => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var started = new TaskCompletionSource();
        var response = new TaskCompletionSource<ReleaseCheck.Match?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots,
            checkRelease: (_, _, _, _) => { started.SetResult(); return response.Task; });
        try
        {
            window.Show();
            window.ShowAbout();
            WaitForCheck(window);
            string normal = window.UpdateConnection.Text;
            if (!during) slots.Values[RemoteSlot.Pending] = "review";
            Click(window.CheckUpdate);
            if (during)
            {
                WaitForCheck(window, () => started.Task.IsCompleted);
                slots.Values[RemoteSlot.Pending] = "review";
            }
            response.SetResult(new("99.0.0", "windows-v99.0.0"));
            WaitForCheck(window, () => normal != window.UpdateConnection.Text);
            Assert.Equal(during, started.Task.IsCompleted);
            Assert.False(window.CheckUpdate.IsEnabled);
            Assert.Empty(window.UpdateStatus.Text);
            Assert.False(window.MatchedReleaseLink.IsVisible);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task RememberingStylesCannotUnlockAPartiallySavedServiceDraft() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailWrite = (key, value) => key == RemoteSlot.Pending && value == null
        };
        int saves = 0;
        PreferencesWindow Open()
        {
            var window = new PreferencesWindow(new(), _ => saves++, remoteSlots: slots);
            window.Show();
            window.ServicesPage.IsSelected = true;
            WaitForServices(window);
            return window;
        }

        var window = Open();
        try
        {
            window.SetStyleSavePending(true);
            Assert.False(window.SaveButton.IsEnabled);
            Click(window.SaveButton);
            Assert.Equal(0, saves);
            window.SetStyleSavePending(false);
            Assert.True(window.SaveButton.IsEnabled);

            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            panel.Updates.SelectedIndex = (int)ProxyOverride.Direct;
            Click(window.SaveButton);
            Assert.Equal(1, saves);
            Assert.False(window.SaveButton.IsEnabled);
            foreach (bool refreshed in new[] { false, true })
            {
                window.SetStyleSavePending(true);
                if (refreshed) window.RefreshRememberedStyles(new() { ToolStyles = new() { ["Arrow"] = new(1, 4) } });
                window.SetStyleSavePending(false);
                Assert.False(window.SaveButton.IsEnabled);
                Click(window.SaveButton);
                Assert.Equal(1, saves);
                Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
            }
        }
        finally { window.Close(); }

        slots.FailWrite = (_, _) => false;
        var reopened = Open();
        try
        {
            var panel = Assert.IsType<ProxySettings>(reopened.ProxyPanel.Children[0]);
            Assert.False(panel.Confirmed);
            Assert.True(reopened.SaveButton.IsEnabled);
            Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
            panel.Reviewed.IsChecked = true;
            Click(reopened.SaveButton);
            Assert.Equal(2, saves);
            Assert.Equal(ProxyOverride.Direct, RemoteProxyStore.Read(slots).Updates);
        }
        finally { if (reopened.IsVisible) reopened.Close(); }
    });

    [Fact]
    public Task EditingTheNetworkCancelsTheCheckAndRequiresAnExplicitSaveOrDiscard() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var started = new TaskCompletionSource<CancellationToken>();
        var response = new TaskCompletionSource<ReleaseCheck.Match?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots,
            checkRelease: (_, _, _, token) => { started.SetResult(token); return response.Task; });
        try
        {
            window.Show();
            window.ShowAbout();
            WaitForCheck(window);
            string normal = window.UpdateConnection.Text;
            Click(window.CheckUpdate);
            WaitForCheck(window, () => started.Task.IsCompleted);
            window.EditUpdateNetwork.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
            Assert.True(window.ServicesPage.IsSelected);
            WaitForServices(window);
            Assert.True(window.ProxyTab.IsSelected);
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            panel.Updates.SelectedIndex = (int)ProxyOverride.Direct;
            Assert.True(started.Task.GetAwaiter().GetResult().IsCancellationRequested);
            response.SetResult(new("99.0.0", "windows-v99.0.0"));
            window.ShowAbout();
            WaitForCheck(window, () => normal != window.UpdateConnection.Text);
            Assert.False(window.CheckUpdate.IsEnabled);
            Assert.Empty(window.UpdateStatus.Text);
            Assert.False(window.MatchedReleaseLink.IsVisible);
            Assert.Empty(slots.Values);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task UpdateChannelIsAManualDraftAndChangingItClearsPreviousOffers(bool save) => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        UpdateChannel? checkedChannel = null;
        var window = new PreferencesWindow(new(DelaySeconds: 7), value => saved = value,
            checkRelease: (_, channel, _, _) =>
            {
                checkedChannel = channel;
                return Task.FromResult<ReleaseCheck.Match?>(new("99.0.0", "windows-v99.0.0", true));
            }, remoteSlots: new RemoteSettingsDraftTests.MemorySlots());
        try
        {
            window.Show();
            window.ShowAbout();
            WaitForCheck(window);
            Assert.Equal("UpdateChannel", AutomationProperties.GetAutomationId(window.ChannelChoice));
            Assert.Null(checkedChannel);
            Assert.False(window.Unsaved.IsVisible);
            var initial = Assert.IsType<UpdateChannel>(window.ChannelChoice.SelectedValue);
            Assert.Equal(initial != UpdateChannel.Stable, window.ChannelChoice.IsEnabled);
            Click(window.CheckUpdate);
            WaitForCheck(window);
            Assert.Equal(initial, checkedChannel);
            Assert.True(window.MatchedReleaseLink.IsVisible);
            Assert.Contains(Ui.Chinese ? "不会自动迁移" : "won’t migrate automatically", window.UpdateStatus.Text);
            window.ChannelChoice.SelectedValue = UpdateChannel.Stable;
            if (initial != UpdateChannel.Stable)
            {
                Assert.False(window.MatchedReleaseLink.IsVisible);
                Assert.Empty(window.UpdateStatus.Text);
                Assert.True(window.Unsaved.IsVisible);
                Assert.Equal(initial, checkedChannel);
                Click(window.CheckUpdate);
                WaitForCheck(window);
                Assert.Equal(UpdateChannel.Stable, checkedChannel);
            }
            Click(save ? window.SaveButton : window.CancelButton);
            if (save)
            {
                Assert.NotNull(saved);
                Assert.Equal(initial == UpdateChannel.Stable ? UpdateChannel.Installed : UpdateChannel.Stable,
                    saved.UpdateChannel);
                Assert.Equal(7, saved.DelaySeconds);
            }
            else Assert.Null(saved);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task AboutClearsThePreviousReleaseLinkWhileRetryingAndAfterFailure() => StaThread.Run(() =>
    {
        var response = new TaskCompletionSource<ReleaseCheck.Match?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException(),
            checkRelease: (_, _, _, _) => response.Task, remoteSlots: new RemoteSettingsDraftTests.MemorySlots());

        try
        {
            window.Show();
            window.ShowAbout();
            WaitForCheck(window);
            Assert.False(window.MatchedReleaseLink.IsVisible);
            Click(window.CheckUpdate);
            response.SetResult(new ReleaseCheck.Match("99.0.0", "windows-v99.0.0"));
            WaitForCheck(window);
            Assert.True(window.MatchedReleaseLink.IsVisible);
            Assert.Contains("99.0.0", window.UpdateStatus.Text);

            response = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(window.CheckUpdate);
            Assert.False(window.MatchedReleaseLink.IsVisible);
            Assert.Equal(Ui.CheckingUpdates, window.UpdateStatus.Text);
            response.SetException(new System.Net.Http.HttpRequestException());
            WaitForCheck(window);
            Assert.False(window.MatchedReleaseLink.IsVisible);
            Assert.Equal(Ui.UpdateCheckFailed, window.NoticeText.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SwapAndResetAreScopedAndCancelDoesNotApply() => StaThread.Run(() =>
    {
        var settings = new CapturePreferences(null, "jpeg", 78, 8, PinBinding: "F23") { StartWithLoupe = true };
        bool saved = false;
        var window = new PreferencesWindow(settings, _ => saved = true);
        void ApplyLayout()
        {
            // The expander's content visibility is applied by its WPF template.
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        try
        {
            window.Show();
            Click(window.Swap);
            Assert.Equal(CaptureShortcut.Parse("F23"), window.Shortcut.SelectedItem);
            Assert.Equal(Ui.Disabled, window.PinKey.SelectedItem);
            Click(window.Defaults);
            Assert.Equal(CaptureShortcut.Digit(9), window.Shortcut.SelectedItem);
            Assert.Equal(Ui.Disabled, window.PinKey.SelectedItem);
            Assert.Equal(1, window.LoupeMode.SelectedIndex);
            Assert.Equal("8", window.Delay.Text);
            window.CapturePage.IsSelected = true;
            ApplyLayout();
            Assert.False(window.AdvancedLoupe.IsExpanded);
            Assert.False(window.LoupeMode.IsVisible);
            window.AdvancedLoupe.IsExpanded = true;
            ApplyLayout();
            Assert.True(window.LoupeMode.IsVisible);
            window.LoupeScale.Value = 17;
            window.OutputPage.IsSelected = true;
            ApplyLayout();
            Assert.False(window.LoupeMode.IsVisible);
            window.CapturePage.IsSelected = true;
            ApplyLayout();
            Assert.True(window.AdvancedLoupe.IsExpanded);
            Assert.True(window.LoupeMode.IsVisible);
            Assert.Equal(17, window.LoupeScale.Value);
            Click(window.CaptureDefaults);
            Assert.Equal(1, window.LoupeMode.SelectedIndex);
            Assert.Equal(17, window.LoupeScale.Value);
            Click(window.LoupeDefaults);
            Assert.Equal(0, window.LoupeMode.SelectedIndex);
            Assert.Equal(new LoupePreferences().Scale, window.LoupeScale.Value);
            Assert.Equal("0", window.Delay.Text);
            Assert.Equal("78", window.Quality.Text);
            window.LoupeMode.SelectedIndex = 2;
            window.LoupeScale.Value = 14;
            Assert.Equal(2, window.LoupeMode.SelectedIndex);
            Assert.Equal(14, window.LoupeScale.Value);
        }
        finally { window.Close(); }
        Assert.False(saved);
    });

    [Fact]
    public Task ConflictsAndInvalidFieldsReturnToTheRightPage() => StaThread.Run(() =>
    {
        bool saved = false;
        var window = new PreferencesWindow(new(), _ => saved = true, _ => LoginStartupState.RequiresInstallation);
        try
        {
            window.Show();
            window.PinKey.SelectedItem = CaptureShortcut.Digit(9);
            Assert.Equal(Visibility.Visible, window.Conflict.Visibility);
            window.SystemPage.IsSelected = true;
            Click(window.SaveButton);
            Assert.True(window.KeysPage.IsSelected);
            Click(window.Defaults);
            Assert.Equal(Visibility.Collapsed, window.Conflict.Visibility);
            window.Delay.Text = "31";
            Click(window.SaveButton);
            Assert.True(window.CapturePage.IsSelected);
            window.Delay.Text = "5";
            window.Quality.Text = "101";
            Click(window.SaveButton);
            Assert.True(window.OutputPage.IsSelected);
            Assert.False(saved);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task StartupRefreshAndToggleCompleteOnTheDispatcherWithoutASynchronizationContext() => StaThread.Run(() =>
    {
        var allowRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changes = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        var window = new PreferencesWindow(new(), _ => throw new InvalidOperationException(), requested =>
        {
            if (requested is bool enabled)
            {
                changes.Enqueue(enabled);
                return enabled ? LoginStartupState.Registered : LoginStartupState.Off;
            }
            allowRead.Task.GetAwaiter().GetResult();
            return LoginStartupState.Blocked;
        }) { Width = 540 };

        void WithoutContext(Action action)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try { action(); }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        void WaitForUpdate()
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            var elapsed = Stopwatch.StartNew();
            timer.Tick += (_, _) =>
            {
                if (window.StartupToggle.IsEnabled || elapsed.Elapsed >= TimeSpan.FromSeconds(5))
                    frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.True(window.StartupToggle.IsEnabled);
        }

        try
        {
            window.Show();
            WithoutContext(() => window.SystemPage.IsSelected = true);
            Assert.False(window.StartupToggle.IsEnabled);
            allowRead.SetResult();
            WaitForUpdate();
            Assert.True(window.StartupToggle.IsChecked);
            Assert.True(window.StartupScope.IsVisible);
            Assert.Contains(Ui.Chinese ? "立即生效" : "immediately", window.StartupScope.Text);
            Assert.False(window.Unsaved.IsVisible);
            Assert.Equal(Visibility.Visible, window.StartupApps.Visibility);

            WithoutContext(() =>
            {
                window.StartupToggle.IsChecked = false;
                window.StartupToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            });
            WaitForUpdate();
            Assert.False(window.StartupToggle.IsChecked);
            Assert.Equal(Visibility.Collapsed, window.StartupApps.Visibility);
            Assert.False(window.Unsaved.IsVisible);
            window.Delay.Text = "13";
            Assert.True(window.Unsaved.IsVisible);
            Click(window.CancelButton);
            Assert.False(Assert.Single(changes));
        }
        finally
        {
            allowRead.TrySetResult();
            if (window.IsVisible) window.Close();
        }
    });

    [Fact]
    public Task SaveIncludesSwappedBindingsAndCaptureBehavior() => StaThread.Run(() =>
    {
        CapturePreferences? saved = null;
        var window = new PreferencesWindow(new(PinBinding: "F23"), value => saved = value);
        window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
        {
            Click(window.Swap);
            window.CapturePage.IsSelected = true;
            window.Delay.Text = "3";
            window.LoupeMode.SelectedIndex = 1;
            window.Smart.IsChecked = window.DoubleCopy.IsChecked = false;
            Click(window.SaveButton);
            if (window.IsVisible) window.Close();
        });
        window.ShowDialog();
        Assert.NotNull(saved);
        Assert.Equal(CaptureShortcut.Parse("F23"), saved.Shortcut);
        Assert.Equal(CaptureShortcut.Digit(9), saved.PinShortcut);
        Assert.Equal(3, saved.DelaySeconds);
        Assert.True(saved.StartWithLoupe);
        Assert.False(saved.SmartWindowSelection);
        Assert.False(saved.DoubleClickCopy);
    });

    [Fact]
    public Task ExplicitWindowSelectionWorksWithSmartSelectionOff() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        PixelRect bounds = new(work.X, work.Y, 480, 240);
        var frame = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)],
            targets: [new(1, 1, bounds)], cursorPosition: () => new(bounds.X + 40, bounds.Y + 50),
            preferences: new() { SmartWindowSelection = false, Loupe = new(Disabled: true) });
        var result = session.Interact(Stopwatch.GetTimestamp());
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var overlay = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
            .Select(s => s.RootVisual).OfType<OverlayWindow>().Single();
        overlay.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(overlay)!, 0, Key.M)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.Null(session.ProbePoint);
        foreach (var key in new[] { Key.W, Key.C })
            overlay.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(overlay)!, 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.True(result.IsCompletedSuccessfully);
        Assert.Equal(bounds, result.GetAwaiter().GetResult()?.Bounds);
    });

    [Fact]
    public Task CaptureToolbarLoupeOptionsUpdateTheExistingSample() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        PixelRect bounds = new(work.X, work.Y, 480, 240);
        PixelPoint point = new(bounds.X + 20, bounds.Y + 20);
        var frame = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)], cursorPosition: () => point);
        _ = session.Interact(Stopwatch.GetTimestamp());
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var overlay = PresentationSource.CurrentSources.Cast<PresentationSource>()
            .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
            .Select(s => s.RootVisual).OfType<OverlayWindow>().Single();
        overlay.ShowActions(new PixelRect(bounds.X + 10, bounds.Y + 10, 150, 70));
        overlay.UpdateLayout();
        var toggle = Descendants<Button>(overlay).Single(b => AutomationProperties.GetName(b) == $"{Ui.LoupeOff} (M)");
        Click(toggle);
        Assert.Equal($"{Ui.LoupeOn} (M)", AutomationProperties.GetName(toggle));
        Assert.Equal(point, session.ProbePoint);
        var menu = overlay.LoupeMenu;
        Assert.True(menu.IsOpen);
        Assert.Same(toggle, menu.PlacementTarget);
        Assert.False(overlay.MoreMenu.IsOpen);
        var zoom = Assert.IsType<MenuItem>(menu.Items[0]);
        var option = zoom.Items.Cast<MenuItem>()
            .Single(item => AutomationProperties.GetAutomationId(item) == "CaptureMagnifierZoom7");
        option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        Assert.Equal(point, session.ProbePoint);
        var loupe = Descendants<PixelLoupe>(overlay).Single();
        var body = Assert.IsType<StackPanel>(loupe.Child);
        Assert.Equal(63, Assert.IsType<Grid>(body.Children[0]).Width);
        Assert.Contains("#000000", Assert.IsType<TextBlock>(body.Children[1]).Text);
        Click(toggle);
        Assert.Null(session.ProbePoint);
        Assert.Equal($"{Ui.LoupeOff} (M)", AutomationProperties.GetName(toggle));
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (int i in Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root)))
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var result in Descendants<T>(child)) yield return result;
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public Task CaptureBehaviorUsesSavedOptions(bool smart, bool doubleCopy) =>
        StaThread.Run(() =>
        {
            var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
            PixelRect bounds = new(work.X, work.Y, 480, 240);
            var frame = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
            PixelPoint cursor = new(bounds.X + 60, bounds.Y + 70);
            var preferences = new CapturePreferences
            {
                SmartWindowSelection = smart, StartWithLoupe = true, DoubleClickCopy = doubleCopy
            };
            using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)],
                targets: [new(1, 1, bounds)], cursorPosition: () => cursor, preferences: preferences);
            var result = session.Interact(Stopwatch.GetTimestamp());
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var overlay = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(s => s.Dispatcher == Dispatcher.CurrentDispatcher)
                .Select(s => s.RootVisual).OfType<OverlayWindow>().Single();
            void Press(Key key) => overlay.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(overlay)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            void Release() => overlay.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Assert.Equal(cursor, session.ProbePoint);
            Press(Key.M);
            Assert.Null(session.ProbePoint);
            session.Press(overlay, false);
            Release();
            if (!smart)
            {
                session.Press(overlay, true);
                Assert.False(result.IsCompleted);
                Release();
                Press(Key.C);
                Assert.True(result.IsCompletedSuccessfully);
                Assert.Equal(new PixelRect(cursor.X, cursor.Y, 1, 1), result.GetAwaiter().GetResult()?.Bounds);
                return;
            }
            session.Press(overlay, true);
            if (!doubleCopy)
            {
                Assert.False(result.IsCompleted);
                Release();
                Press(Key.C);
            }
            Assert.True(result.IsCompletedSuccessfully);
            Assert.Equal(bounds, result.GetAwaiter().GetResult()?.Bounds);
        });
}
