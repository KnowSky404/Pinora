using System;
using System.Windows.Controls;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private readonly IRemoteSlots remoteSlots;
    private RemoteSettingsDraft? remoteDraft;
    private ProxySettings? network;
    private bool RemoteChanged => remoteDraft?.Changed == true || network?.Changed == true;

    private void InitializeNetwork()
    {
        // Opening an unrelated settings page should never touch the service credential slots.
        ServicesPage.Selected += (_, _) =>
        {
            if (remoteDraft != null) return;
            remoteDraft = new RemoteSettingsDraft(remoteSlots);
            network = new ProxySettings(remoteDraft, RefreshRemote, InvalidateUpdate);
            ProxyPanel.Children.Add(network);
            Closed += (_, _) => network.InvalidateProbe();
            RefreshRemote();
        };
    }

    private void RefreshRemote()
    {
        network?.InvalidateProbe();
        if (network?.Changed == true) InvalidateUpdate();
        RefreshServiceRows();
        UpdateDraft();
    }

    private bool ProfileUnavailable(ServiceKind kind) => remoteDraft?.Unavailable(kind) != false;
    private ServiceProfile? DraftProfile(ServiceKind kind) => remoteDraft?.Profile(kind);
    private string DraftRoute(ServiceKind kind) => network?.Route(kind) ?? "";

    private void StageProfile(ServiceKind kind, ServiceProfile? profile)
    {
        remoteDraft!.Stage(kind, profile);
        RefreshRemote();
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
                SaveButton.IsEnabled = false;
                ShowNotice(Ui.Chinese ? "设置已保存，远程发送仍暂停。请关闭并重新打开设置，核对服务与代理。"
                    : "Settings saved. Sending is still paused. Close and reopen Settings to review services and proxy.",
                    persistent: true);
                return false;
            }
            ShowNotice(error.RecoveryRequired
                ? Ui.Chinese ? "保存未完成，远程发送已暂停。请重新打开设置并核对服务与代理。"
                    : "Save incomplete. Sending paused. Reopen Settings and review services and proxy."
                : Ui.Chinese ? "配置已变更或无法写入。请核对其他窗口的修改和 Windows 凭据管理器后重试。"
                    : "Settings changed or could not be written. Review other windows and Windows Credential Manager.",
                persistent: true);
            return false;
        }
    }
}
