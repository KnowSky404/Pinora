using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private void InitializeServices()
    {
        ServicesPage.Content = Ui.Chinese ? "远程服务" : "Remote services";
        ProfilesTab.Header = Ui.Chinese ? "服务配置" : "Profiles";
        ProxyTab.Header = Ui.Chinese ? "网络与代理" : "Network & proxy";
        ServiceScope.Text = Ui.Chinese
            ? "选择仅用于编辑和测试连接。保存后，到工作窗口载入配置并确认发送。密钥和密码在工作窗口单独管理，更改立即生效。"
            : "Selections apply only to editing and connection tests. After saving, load a profile and confirm sending in the service window. Key and password changes there apply immediately.";
        OcrProfileTitle.Text = Ui.RemoteOCR;
        TranslationProfileTitle.Text = Ui.RemoteTranslation;
        UploadProfileTitle.Text = Ui.Chinese ? "MicroBin 图片分享" : "MicroBin sharing";
        InitializePicker(OcrSlot, ServiceKind.RemoteOcr);
        InitializePicker(TranslationSlot, ServiceKind.RemoteTranslation);
        OcrProfile.Click += (_, _) => EditProfile(ServiceKind.RemoteOcr);
        TranslationProfile.Click += (_, _) => EditProfile(ServiceKind.RemoteTranslation);
        UploadProfile.Click += (_, _) => EditProfile(ServiceKind.MicroBin);
    }

    private void ShowProxyPage() => ProxyTab.IsSelected = true;

    private void InitializePicker(ComboBox picker, ServiceKind kind)
    {
        foreach (var slot in ProfileSlot.For(kind))
            picker.Items.Add(new ComboBoxItem { Tag = slot });
        picker.SelectedIndex = 0;
        picker.SelectionChanged += (_, _) =>
        {
            if (remoteDraft == null || picker.SelectedItem is not ComboBoxItem { Tag: ProfileSlot slot }) return;
            remoteDraft.Select(slot);
            RefreshRemote();
        };
    }

    internal Func<string, bool>? ConfirmProfileReset { get; init; }

    private void EditProfile(ServiceKind kind)
    {
        if (remoteDraft == null) return;
        var slot = remoteDraft.Selected(kind);
        if (remoteDraft.CanReset(slot))
        {
            string title = kind == ServiceKind.RemoteOcr ? Ui.RemoteOCR : Ui.RemoteTranslation;
            string prompt = Ui.Chinese
                ? $"清除“{title}”损坏的配置 {slot.Number}？保存设置后生效，已存密钥会保留。"
                : $"Clear damaged {title} profile {slot.Number}? Save in Settings to apply. Stored keys will be kept.";
            bool reset = ConfirmProfileReset?.Invoke(prompt) ??
                MessageBox.Show(this, prompt, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!reset) return;
            remoteDraft.Stage(slot, null);
        }
        else
        {
            if (remoteDraft.Unavailable(slot)) return;
            var editor = new RemoteProfileSettingsWindow(slot, remoteDraft) { Owner = this };
            if (editor.ShowDialog() != true) return;
            remoteDraft.Stage(slot, editor.Draft);
        }
        RefreshRemote();
    }

    private void RefreshServiceRows()
    {
        if (remoteDraft == null) return;
        Refresh(ServiceKind.RemoteOcr, OcrProfile, OcrProfileTitle, OcrProfileHint, OcrSlot);
        Refresh(ServiceKind.RemoteTranslation, TranslationProfile, TranslationProfileTitle, TranslationProfileHint, TranslationSlot);
        Refresh(ServiceKind.MicroBin, UploadProfile, UploadProfileTitle, UploadProfileHint);

        void Refresh(ServiceKind kind, Button button, TextBlock title, TextBlock hint, ComboBox? picker = null)
        {
            var slot = remoteDraft.Selected(kind);
            if (picker != null)
            {
                foreach (ComboBoxItem item in picker.Items)
                    item.Content = SlotLabel((ProfileSlot)item.Tag);
            }
            bool unavailable = remoteDraft.Unavailable(slot);
            bool reset = remoteDraft.CanReset(slot);
            var profile = remoteDraft.Profile(kind);
            string action = reset ? (Ui.Chinese ? "清除…" : "Clear…")
                : unavailable ? (Ui.Chinese ? "不可用" : "Unavailable")
                : profile == null ? (Ui.Chinese ? "配置…" : "Configure…")
                : (Ui.Chinese ? "编辑…" : "Edit…");
            button.Content = action;
            button.IsEnabled = !unavailable || reset;
            string summary = reset ? (Ui.Chinese ? "配置损坏，可清除后重新配置。" : "Damaged profile. Clear it to configure it again.")
                : unavailable && !slot.IsDefault
                    ? (Ui.Chinese ? "读取失败，请检查 Windows 凭据管理器后重新打开设置。" : "Cannot read profile. Check Windows Credential Manager and reopen Settings.")
                : unavailable
                    ? (Ui.Chinese ? "无法读取。请在对应工作窗口另存或删除配置后重新打开设置。" : "Cannot load profile. Save or delete it in the service window, then reopen Settings.")
                : ProfileSummary(profile);
            hint.Text = $"{summary} · {network?.Route(kind)}";
            string label = picker == null ? title.Text : $"{title.Text} · {SlotLabel(slot)}";
            AutomationProperties.SetName(button, $"{label} · {action}");
            AutomationProperties.SetHelpText(button, hint.Text);
        }

        string SlotLabel(ProfileSlot slot)
        {
            string title = slot.IsDefault ? (Ui.Chinese ? "默认" : "Default") : slot.Number.ToString();
            if (remoteDraft.Unavailable(slot))
            {
                string state = remoteDraft.CanReset(slot) ? (Ui.Chinese ? "已损坏" : "Damaged")
                    : (Ui.Chinese ? "读取失败" : "Unreadable");
                return $"{title} · {state}";
            }
            string name = remoteDraft.Entry(slot)?.Name ?? (Ui.Chinese ? "空" : "Empty");
            return slot.IsDefault ? title : $"{title} · {name}";
        }
    }

    // The address and account are shown only while editing this service.
    private static string ProfileSummary(ServiceProfile? profile)
    {
        if (profile == null) return Ui.Chinese ? "未配置" : "Not configured";
        var details = profile.Kind switch
        {
            ServiceKind.MicroBin => profile.AutoCopy
                ? (Ui.Chinese ? "自动复制已验证的链接" : "Auto-copy verified link")
                : (Ui.Chinese ? "手动复制链接" : "Copy link manually"),
            ServiceKind.RemoteTranslation => $"{profile.Model} → {Ui.Choice(ModelClient.Targets[profile.Target])}",
            _ => profile.Model
        };
        return (Ui.Chinese ? "已配置" : "Configured") + " · " + details;
    }
}
