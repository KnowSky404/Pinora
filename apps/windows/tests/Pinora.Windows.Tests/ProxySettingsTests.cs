using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ProxySettingsTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task UpdateOverrideIsIndependentAndShowsTheInheritedPolicyWithoutAnAddress() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            window.ProxyTab.IsSelected = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.Equal("RemoteProxyUpdates", AutomationProperties.GetAutomationId(panel.Updates));
            Assert.Same(panel.UpdatesLabel, AutomationProperties.GetLabeledBy(panel.Updates));
            Assert.Contains("GitHub", panel.UpdatesLabel.Text);
            Assert.Equal(panel.Scope.Text, AutomationProperties.GetHelpText(panel.Updates));
            Assert.Equal(ProxyOverride.System, panel.Value.Updates);
            Assert.False(panel.Changed);
            panel.Updates.SelectedIndex = (int)ProxyOverride.Inherit;
            Assert.True(window.Unsaved.IsVisible);
            Assert.Equal(new RemoteProxy(Updates: ProxyOverride.Inherit), panel.Value);
            Assert.Contains((string)panel.Mode.SelectedItem, panel.Scope.Text);
            panel.Mode.SelectedIndex = (int)ProxyMode.Manual;
            panel.Host.Text = "private.invalid";
            panel.Port.Text = "7890";
            Assert.Contains((string)panel.Mode.SelectedItem, panel.Scope.Text);
            Assert.DoesNotContain(panel.Host.Text, panel.Scope.Text);
            Assert.DoesNotContain(panel.Port.Text, panel.Scope.Text);
            panel.Mode.SelectedIndex = (int)ProxyMode.Direct;
            panel.Updates.SelectedIndex = (int)ProxyOverride.System;
            Assert.False(window.Unsaved.IsVisible);
            panel.Updates.SelectedIndex = (int)ProxyOverride.Direct;
            Assert.True(panel.Changed);
            Assert.Equal(new RemoteProxy(Updates: ProxyOverride.Direct), panel.Value);
            Assert.Equal(3, panel.ProbeService.Items.Count);
            Click(window.CancelButton);
            Assert.Empty(slots.Values);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Theory]
    [InlineData(ProxyOverride.Direct)]
    [InlineData(ProxyOverride.Inherit)]
    public Task OnlyTheSavedUpdateOverrideIsRestored(ProxyOverride choice) => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var proxy = new RemoteProxy(ProxyMode.Manual, "localhost", 1080, Upload: ProxyOverride.Direct);
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);
        var window = new PreferencesWindow(new(), _ => { }, remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            panel.Updates.SelectedIndex = (int)choice;
            Assert.Equal(proxy, RemoteProxyStore.Read(slots));
            Click(window.SaveButton);
            Assert.Equal(RemoteSlot.Proxy, Assert.Single(slots.Values).Key);
            var reopened = new ProxySettings(new RemoteSettingsDraft(slots), () => Assert.Fail());
            Assert.Equal(proxy with { Updates = choice }, reopened.Value);
            Assert.False(reopened.Changed);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task ManualProxyIsDraftOnlyUntilSavedAndValidationFocusesNetworkTab() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var count = 0;
        var window = new PreferencesWindow(new(), _ => count++, remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            window.ProxyTab.IsSelected = true;
            window.UpdateLayout();
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.False(window.Unsaved.IsVisible);
            panel.Mode.SelectedIndex = 2;
            panel.Host.Text = "http://user:pass@example.invalid";
            panel.Port.Text = "7890";
            Assert.True(window.Unsaved.IsVisible);
            window.OutputPage.IsSelected = true;
            Click(window.SaveButton);
            Assert.True(window.ServicesPage.IsSelected);
            Assert.True(window.ProxyTab.IsSelected);
            Assert.Empty(slots.Values);
            panel.Host.Text = "127.0.0.1";
            panel.Port.Text = "65536";
            Click(window.SaveButton);
            Assert.Empty(slots.Values);
            Assert.Equal(0, count);
            panel.Port.Text = "7890";
            panel.Upload.SelectedIndex = 1;
            panel.Translation.SelectedIndex = 2;
            Assert.DoesNotContain(panel.Host.Text, window.OcrProfileHint.Text);
            Assert.NotEqual(panel.Route(ServiceKind.RemoteOcr), panel.Route(ServiceKind.MicroBin));
            Click(window.SaveButton);
            Assert.Equal(1, count);
            Assert.Equal(new RemoteProxy(ProxyMode.Manual, "127.0.0.1", 7890, Translation: ProxyOverride.System,
                Upload: ProxyOverride.Direct), RemoteProxyStore.Read(slots));
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task CancelOrRevertingTheModePreservesSavedProxy() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var proxy = new RemoteProxy(ProxyMode.Manual, "localhost", 1080);
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            window.ProxyTab.IsSelected = true;
            window.UpdateLayout();
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.Equal("localhost", panel.Host.Text);
            panel.Mode.SelectedIndex = 0;
            Assert.True(window.Unsaved.IsVisible);
            panel.Mode.SelectedIndex = 2;
            Assert.False(window.Unsaved.IsVisible);
            panel.Port.Text = "8900";
            Click(window.CancelButton);
            Assert.Equal(proxy, RemoteProxyStore.Read(slots));
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
