using System.Windows;
using System.Windows.Controls;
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
