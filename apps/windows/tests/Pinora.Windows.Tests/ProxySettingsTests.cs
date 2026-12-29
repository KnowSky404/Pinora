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
            SettingsCenterTests.WaitForServices(window);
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
            panel.Mode.SelectedIndex = (int)ProxyMode.Http;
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
        var proxy = new RemoteProxy(ProxyMode.Http, "localhost", 1080, Upload: ProxyOverride.Direct);
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);
        var window = new PreferencesWindow(new(), _ => { }, remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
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

    [Theory]
    [InlineData(ProxyMode.Http)]
    [InlineData(ProxyMode.Socks5)]
    [InlineData(ProxyMode.Https)]
    public Task ManualProxyIsDraftOnlyUntilSavedAndValidationFocusesNetworkTab(ProxyMode mode) => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var count = 0;
        var window = new PreferencesWindow(new(), _ => count++, remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            window.ProxyTab.IsSelected = true;
            window.UpdateLayout();
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.False(window.Unsaved.IsVisible);
            panel.Mode.SelectedIndex = (int)mode;
            Assert.True(panel.ManualFields.IsVisible);
            panel.Host.Text = "http://user:pass@example.invalid";
            panel.Port.Text = "7890";
            Assert.True(window.Unsaved.IsVisible);
            window.OutputPage.IsSelected = true;
            Click(window.SaveButton);
            Assert.True(window.ServicesPage.IsSelected);
            Assert.True(window.ProxyTab.IsSelected);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(panel.Host.Text, panel.Host.SelectedText);
            Assert.Empty(slots.Values);
            panel.Host.Text = "127.0.0.1";
            panel.Port.Text = "65536";
            Click(window.SaveButton);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(panel.Port.Text, panel.Port.SelectedText);
            Assert.Empty(slots.Values);
            Assert.Equal(0, count);
            panel.Port.Text = "7890";
            panel.Upload.SelectedIndex = 1;
            panel.Translation.SelectedIndex = 2;
            Assert.DoesNotContain(panel.Host.Text, window.OcrProfileHint.Text);
            Assert.Equal((string)panel.Mode.SelectedItem, panel.Route(ServiceKind.RemoteOcr));
            Assert.Equal((string)panel.Upload.SelectedItem, panel.Route(ServiceKind.MicroBin));
            Assert.Equal((string)panel.Translation.SelectedItem, panel.Route(ServiceKind.RemoteTranslation));
            Click(window.SaveButton);
            Assert.Equal(1, count);
            var reopened = new ProxySettings(new RemoteSettingsDraft(slots), () => Assert.Fail());
            Assert.Equal(new RemoteProxy(mode, "127.0.0.1", 7890, Translation: ProxyOverride.System,
                Upload: ProxyOverride.Direct), reopened.Value);
            Assert.False(reopened.Changed);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task CancelOrRevertingTheModePreservesSavedProxy() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var proxy = new RemoteProxy(ProxyMode.Http, "localhost", 1080, Updates: ProxyOverride.Inherit);
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);
        var window = new PreferencesWindow(new(), _ => Assert.Fail(), remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            window.ProxyTab.IsSelected = true;
            window.UpdateLayout();
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            panel.Mode.SelectedIndex = (int)ProxyMode.Socks5;
            Assert.True(window.Unsaved.IsVisible);
            Assert.Equal(proxy with { Mode = ProxyMode.Socks5 }, panel.Value);
            Assert.Contains("SOCKS5", window.OcrProfileHint.Text);
            Assert.Contains("SOCKS5", panel.Scope.Text);
            Assert.DoesNotContain(proxy.Host, panel.Scope.Text);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Contains("SOCKS5", AutomationProperties.GetHelpText(panel.Mode));
            panel.Mode.SelectedIndex = (int)ProxyMode.Direct;
            Assert.False(panel.ManualFields.IsVisible);
            Assert.Equal("", panel.Value.Host);
            Assert.Equal(0, panel.Value.Port);
            panel.Mode.SelectedIndex = (int)ProxyMode.Http;
            Assert.False(window.Unsaved.IsVisible);
            Assert.Contains("HTTP", window.OcrProfileHint.Text);
            Assert.DoesNotContain("SOCKS5", panel.Scope.Text);
            panel.Mode.SelectedIndex = (int)ProxyMode.Socks5;
            panel.Port.Text = "8900";
            Click(window.CancelButton);
            Assert.Equal(proxy, RemoteProxyStore.Read(slots));
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task HttpsAccountIsValidatedAndNeverFollowsAnEndpointChange() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var proxy = new RemoteProxy(ProxyMode.Https, "proxy.invalid", 8443, Upload: ProxyOverride.Direct,
            Updates: ProxyOverride.Inherit, User: "private-account");
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);
        var window = new PreferencesWindow(new(), _ => { }, remoteSlots: slots);
        try
        {
            window.Show();
            window.ServicesPage.IsSelected = true;
            SettingsCenterTests.WaitForServices(window);
            window.ProxyTab.IsSelected = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var panel = Assert.IsType<ProxySettings>(window.ProxyPanel.Children[0]);
            Assert.True(panel.AccountFields.IsVisible);
            Assert.Same(panel.AccountLabel, AutomationProperties.GetLabeledBy(panel.Account));
            Assert.True(panel.ManagePassword.IsEnabled);
            Assert.False(panel.Changed);
            Assert.Contains("Basic", window.OcrProfileHint.Text);
            Assert.DoesNotContain("Basic", window.UploadProfileHint.Text);
            Assert.Contains("Basic", panel.Scope.Text);
            Assert.DoesNotContain(proxy.User, panel.Scope.Text);
            Assert.DoesNotContain(proxy.Host, panel.Scope.Text);

            panel.Host.Text = "next.invalid";
            Assert.Empty(panel.Account.Text);
            Assert.False(panel.ManagePassword.IsEnabled);
            panel.Account.Text = proxy.User;
            panel.Port.Text = "443";
            Assert.Empty(panel.Value.User);
            panel.Account.Text = proxy.User;
            panel.Mode.SelectedIndex = (int)ProxyMode.Http;
            Assert.False(panel.AccountFields.IsVisible);
            Assert.Empty(panel.Value.User);
            panel.Mode.SelectedIndex = (int)ProxyMode.Https;
            Assert.Empty(panel.Account.Text);
            Assert.DoesNotContain("Basic", panel.Scope.Text);
            panel.Account.Text = " bad:user";
            Assert.False(panel.ManagePassword.IsEnabled);
            Assert.False(panel.EditPassword(_ => throw new InvalidOperationException()));
            window.OutputPage.IsSelected = true;
            Click(window.SaveButton);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(window.ProxyTab.IsSelected);
            Assert.Equal(panel.Account.Text, panel.Account.SelectedText);
            Assert.Equal(proxy, RemoteProxyStore.Read(slots));

            panel.Account.Text = "new-user";
            Assert.True(panel.ManagePassword.IsEnabled);
            Click(window.SaveButton);
            Assert.Equal(proxy with { Host = "next.invalid", Port = 443, User = "new-user" }, RemoteProxyStore.Read(slots));
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    [Fact]
    public Task PasswordEditTargetsTheDraftAndOnlyAppliedChangesResetProbeResults() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var panel = new ProxySettings(new RemoteSettingsDraft(slots), () => { });
        panel.Mode.SelectedIndex = (int)ProxyMode.Https;
        panel.Account.Text = "account";
        Assert.False(panel.ManagePassword.IsEnabled);
        panel.Host.Text = "proxy.invalid";
        panel.Port.Text = "443";
        panel.Account.Text = "account";
        panel.ProbeStatus.Text = "old result";
        Assert.False(panel.EditPassword(_ => false));
        Assert.Equal("old result", panel.ProbeStatus.Text);
        Assert.True(panel.EditPassword(target =>
        {
            Assert.Equal("account", target.User);
            Assert.Equal(new Uri("https://proxy.invalid:443"), target.Address);
            return true;
        }));
        Assert.NotEqual("old result", panel.ProbeStatus.Text);
        Assert.True(panel.Changed);
        Assert.Empty(slots.Values);
    });
}
