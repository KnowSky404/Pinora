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
            ? "在设置中保存后，到对应窗口载入配置并确认发送。密钥和密码在对应窗口单独管理，更改立即生效。"
            : "Save in Settings, then load a profile and confirm sending in its service window. Changes to keys and passwords there take effect immediately.";
        OcrProfileTitle.Text = Ui.RemoteOCR;
        TranslationProfileTitle.Text = Ui.RemoteTranslation;
        UploadProfileTitle.Text = Ui.Chinese ? "MicroBin 图片分享" : "MicroBin sharing";
        OcrProfile.Click += (_, _) => EditProfile(ServiceKind.RemoteOcr);
        TranslationProfile.Click += (_, _) => EditProfile(ServiceKind.RemoteTranslation);
        UploadProfile.Click += (_, _) => EditProfile(ServiceKind.MicroBin);
    }

    private void ShowProxyPage() => ProxyTab.IsSelected = true;

    private void EditProfile(ServiceKind kind)
    {
        if (ProfileUnavailable(kind)) return;
        var editor = new RemoteProfileSettingsWindow(kind, DraftProfile(kind)) { Owner = this };
        if (editor.ShowDialog() == true)
            StageProfile(kind, editor.Draft);
    }

    private void RefreshServiceRows()
    {
        Refresh(ServiceKind.RemoteOcr, OcrProfile, OcrProfileTitle, OcrProfileHint);
        Refresh(ServiceKind.RemoteTranslation, TranslationProfile, TranslationProfileTitle, TranslationProfileHint);
        Refresh(ServiceKind.MicroBin, UploadProfile, UploadProfileTitle, UploadProfileHint);

        void Refresh(ServiceKind kind, Button button, TextBlock title, TextBlock hint)
        {
            bool unavailable = ProfileUnavailable(kind);
            var profile = unavailable ? null : DraftProfile(kind);
            string action = unavailable ? (Ui.Chinese ? "不可用" : "Unavailable")
                : profile == null ? (Ui.Chinese ? "配置…" : "Configure…")
                : (Ui.Chinese ? "编辑…" : "Edit…");
            button.Content = action;
            button.IsEnabled = !unavailable;
            string summary = unavailable
                ? (Ui.Chinese ? "无法读取。请在对应工作窗口另存或删除配置后重新打开设置。" : "Cannot load profile. Save or delete it in the service window, then reopen Settings.")
                : ProfileSummary(profile);
            hint.Text = $"{summary} · {DraftRoute(kind)}";
            AutomationProperties.SetName(button, $"{title.Text} · {action}");
            AutomationProperties.SetHelpText(button, hint.Text);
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
