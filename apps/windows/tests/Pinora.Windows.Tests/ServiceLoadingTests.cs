using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ServiceLoadingTests
{
    [Theory]
    [InlineData("ready")]
    [InlineData("cancel")]
    [InlineData("about")]
    [InlineData("save")]
    public Task SlowMetadataReadDoesNotBlockOtherSettings(string finish) => StaThread.Run(() =>
    {
        using var release = new ManualResetEventSlim();
        int reads = 0, reader = 0;
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailRead = _ =>
            {
                reader = Environment.CurrentManagedThreadId;
                Interlocked.Increment(ref reads);
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                return false;
            },
            FailWrite = (_, _) => throw new InvalidOperationException()
        };
        CapturePreferences? saved = null;
        var window = new PreferencesWindow(new(), value => saved = value, remoteSlots: slots);
        try
        {
            window.Show();
            window.OutputPage.IsSelected = true;
            Assert.Equal(0, Volatile.Read(ref reads));
            window.ServicesPage.IsSelected = true;
            StaThread.Until(() => Volatile.Read(ref reads) != 0);
            Assert.NotEqual(Environment.CurrentManagedThreadId, reader);
            Assert.Equal("SettingsServiceStatus", AutomationProperties.GetAutomationId(window.ServiceStatus));
            Assert.True(window.ServiceStatus.IsVisible);
            Assert.False(window.ServiceTabs.IsVisible);
            Assert.Empty(window.ProxyPanel.Children);
            Assert.False(window.Unsaved.IsVisible);
            window.CapturePage.IsSelected = true;
            window.Delay.Text = "7";
            Assert.True(window.Unsaved.IsVisible);
            if (finish == "ready")
            {
                window.ServicesPage.IsSelected = true;
                release.Set();
                SettingsCenterTests.WaitForServices(window);
                Assert.True(window.ServiceTabs.IsVisible);
                Assert.False(window.ServiceStatus.IsVisible);
                Assert.True(window.Unsaved.IsVisible);
                window.OutputPage.IsSelected = true;
                window.ServicesPage.IsSelected = true;
                Assert.Equal(Enum.GetValues<RemoteSlot>().Length, Volatile.Read(ref reads));
                Assert.Single(window.ProxyPanel.Children);
            }
            else
            {
                if (finish == "about")
                {
                    window.ShowAbout();
                    Assert.False(window.CheckUpdate.IsEnabled);
                }
                var button = finish == "save" ? window.SaveButton : window.CancelButton;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(window.IsVisible);
                if (finish == "save") Assert.Equal(7, saved!.DelaySeconds);
                else Assert.Null(saved);
                release.Set();
                // Wait for the draft to leave the storage gate, then drain any late dispatcher work.
                var done = Task.Run(() => { lock (RemoteProxyStore.Gate) { } });
                StaThread.Until(() => done.IsCompletedSuccessfully);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.Equal(1, Volatile.Read(ref reads));
                Assert.Empty(window.ProxyPanel.Children);
            }
            Assert.Empty(slots.Values);
        }
        finally
        {
            release.Set();
            if (window.IsVisible) window.Close();
        }
    });

    [Fact]
    public Task UnexpectedReadFailureLeavesOtherSettingsUsableWithoutShowingDetails() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailRead = _ => throw new InvalidOperationException("private.invalid")
        };
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            StaThread.Until(() => window.ServiceStatus.Text.Contains(Ui.Chinese ? "重试" : "try again"));
            Assert.DoesNotContain("private.invalid", window.ServiceStatus.Text);
            Assert.False(window.ServiceTabs.IsVisible);
            Assert.Empty(window.ProxyPanel.Children);
            window.CapturePage.IsSelected = true;
            Assert.True(window.Delay.IsEnabled);
            Assert.True(window.SaveButton.IsEnabled);
            Assert.False(window.Unsaved.IsVisible);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task AboutLinkFocusesTheUpdateRouteOnlyIfTheUserStayed(bool stay, bool loaded) => StaThread.Run(() =>
    {
        using var release = new ManualResetEventSlim();
        var slots = new RemoteSettingsDraftTests.MemorySlots
        {
            FailRead = slot => slot == RemoteSlot.Ocr && !release.Wait(TimeSpan.FromSeconds(5))
        };
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots);
        try
        {
            window.Show();
            if (loaded)
            {
                release.Set();
                window.ServicesPage.IsSelected = true;
                SettingsCenterTests.WaitForServices(window);
                Assert.True(window.ProfilesTab.IsSelected);
            }
            window.ShowAbout();
            StaThread.Until(() => window.CheckUpdate.IsEnabled);
            window.EditUpdateNetwork.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
            Assert.True(window.ProxyTab.IsSelected);
            Assert.True(window.ServicesPage.IsKeyboardFocusWithin);
            if (!stay)
            {
                window.CapturePage.IsSelected = true;
                window.UpdateLayout();
                Assert.True(window.Delay.Focus());
            }
            release.Set();
            SettingsCenterTests.WaitForServices(window);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.True(stay ? panel.Updates.IsKeyboardFocusWithin : window.Delay.IsKeyboardFocused);
            Assert.Equal(stay, window.ServicesPage.IsSelected);
        }
        finally
        {
            release.Set();
            window.Close();
        }
    });
}
