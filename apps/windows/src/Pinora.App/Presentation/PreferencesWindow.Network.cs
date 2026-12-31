using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private readonly IRemoteSlots remoteSlots;
    private readonly CancellationTokenSource serviceReads = new();
    private RemoteSettingsDraft? remoteDraft;
    private ProxySettings? network;
    private bool requiresReopen;
    private bool remoteRecoveryRequired;
    private bool RemoteChanged => remoteDraft?.Changed == true || network?.Changed == true;

    private void InitializeNetwork()
    {
        ServicesPage.Selected += LoadServices;
    }

    private async void LoadServices(object sender, RoutedEventArgs e)
    {
        // Read once per settings window, only when this page is opened.
        ServicesPage.Selected -= LoadServices;
        if (closed) return;
        ServiceStatus.Text = Ui.Chinese ? "正在读取服务配置和网络设置…" : "Loading profiles and network settings…";
        var token = serviceReads.Token;
        RemoteSettingsDraft draft;
        try
        {
            draft = await Task.Run(() => new RemoteSettingsDraft(remoteSlots, token), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception)
        {
            await OnWindowDispatcher(() => ServiceStatus.Text = Ui.Chinese
                ? "无法读取服务配置，请关闭设置后重试。"
                : "Could not load profiles. Close Settings and try again.").ConfigureAwait(false);
            return;
        }
        await OnWindowDispatcher(() =>
        {
            remoteDraft = draft;
            network = new ProxySettings(draft, RefreshRemote, InvalidateUpdate);
            ProxyPanel.Children.Add(network);
            RefreshRemote();
            ServiceStatus.Visibility = Visibility.Collapsed;
            ServiceTabs.Visibility = Visibility.Visible;
            FocusUpdateRoute();
        }).ConfigureAwait(false);
    }

    private void RefreshRemote()
    {
        network?.InvalidateProbe();
        if (network?.Changed == true) InvalidateUpdate();
        RefreshServiceRows();
        UpdateDraft();
    }

    private bool SaveWithServices(CapturePreferences preferences)
    {
        if (!RemoteChanged || remoteDraft == null || network == null)
        {
            save(preferences);
            return true;
        }

        void Invalid(Control field, string message)
        {
            ShowProxyPage();
            Report(ServicesPage, field, message);
        }

        RemoteProxy proxy = network.Value;
        if (RemoteProxy.IsManual(proxy.Mode) && proxy.Port is < 1 or > 65535)
        {
            Invalid(network.Port, Ui.Chinese ? "代理端口须为 1–65535 的整数。" : "Enter a proxy port from 1 to 65535.");
            return false;
        }
        if (!RemoteProxy.ValidUser(proxy.User))
        {
            Invalid(network.Account, Ui.Chinese ? "代理账户最多 128 个字符，不能含冒号、控制字符或首尾空格。"
                : "Use up to 128 characters without colons, control characters or leading or trailing spaces.");
            return false;
        }
        try { proxy.Validate(); }
        catch (ArgumentException)
        {
            Invalid(network.Host, Ui.Chinese ? "仅填写主机名或 IP 地址，不含协议、端口或凭据。"
                : "Enter only a host name or IP address, without a scheme, port or credentials.");
            return false;
        }
        if (remoteDraft.NetworkUnavailable)
        {
            Invalid(ServiceTabs, Ui.Chinese ? "请检查 Windows 凭据管理器后重新打开设置。"
                : "Check Windows Credential Manager and reopen Settings.");
            return false;
        }
        if (remoteDraft.NeedsReview && !network.Confirmed)
        {
            Invalid(network.Reviewed, Ui.Chinese ? "请先核对并确认网络设置。" : "Review and confirm network settings first.");
            return false;
        }
        try
        {
            remoteDraft.Commit(proxy, network.Confirmed, () => save(preferences));
            return true;
        }
        catch (RemoteSaveException error)
        {
            ServicesPage.IsSelected = true;
            if (error.Saved)
            {
                requiresReopen = true;
                SaveButton.IsEnabled = false;
                ShowNotice(Ui.Chinese ? "设置已保存，远程发送仍暂停。请关闭并重新打开设置，核对服务与代理。"
                    : "Settings saved. Sending is still paused. Close and reopen Settings to review services and proxy.",
                    persistent: true);
                return false;
            }
            // A retry against the same interrupted draft can report only a stale snapshot.
            // Keep the original recovery instructions until the user reopens settings.
            remoteRecoveryRequired |= error.RecoveryRequired;
            ShowNotice(remoteRecoveryRequired
                ? Ui.Chinese ? "保存未完成，远程发送已暂停。请重新打开设置并核对服务与代理。"
                    : "Save incomplete. Sending paused. Reopen Settings and review services and proxy."
                : Ui.Chinese ? "配置已变更或无法写入。请核对其他窗口的修改和 Windows 凭据管理器后重试。"
                    : "Settings changed or could not be written. Review other windows and Windows Credential Manager.",
                persistent: true);
            return false;
        }
    }
}
