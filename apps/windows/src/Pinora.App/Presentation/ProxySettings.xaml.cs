using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class ProxySettings : UserControl
{
    private static string Direct => Ui.Chinese ? "直接连接" : "Direct";
    private static string SystemMode => Ui.Chinese ? "跟随系统" : "System default";
    private static string Manual => Ui.Chinese ? "手动 HTTP 代理" : "Manual HTTP proxy";
    private readonly RemoteSettingsDraft draft;

    internal ProxySettings(RemoteSettingsDraft draft, Action changed)
    {
        this.draft = draft;
        InitializeComponent();
        var proxy = draft.Proxy;
        DefaultLabel.Text = Ui.Chinese ? "远程服务默认连接" : "Default connection for remote services";
        Mode.ItemsSource = new[] { Direct, SystemMode, Manual };
        Mode.SelectedIndex = (int)proxy.Mode;
        HostLabel.Text = Ui.Chinese ? "代理主机" : "Proxy host";
        PortLabel.Text = Ui.Chinese ? "端口" : "Port";
        Host.Text = proxy.Host;
        Port.Text = proxy.Port == 0 ? "" : proxy.Port.ToString(CultureInfo.InvariantCulture);
        OverridesLabel.Text = Ui.Chinese ? "按服务调整" : "Per-service overrides";
        Scope.Text = Ui.Chinese ? "本机翻译始终直连。检查更新使用 .NET 默认网络设置，不受此页影响。"
            : "Local translation always connects directly. Update checks keep the .NET default network settings.";
        foreach (var (box, value) in new[] { (Ocr, proxy.Ocr), (Translation, proxy.Translation), (Upload, proxy.Upload) })
        {
            box.ItemsSource = new[] { Ui.Chinese ? "继承默认" : "Inherit default", Direct, SystemMode };
            box.SelectedIndex = (int)value;
            box.SelectionChanged += (_, _) => changed();
        }

        if (draft.NeedsReview)
        {
            Warning.Visibility = Visibility.Visible;
            IsEnabled = !draft.NetworkUnavailable;
            Warning.Text = draft.NetworkUnavailable
                ? Ui.Chinese ? "无法读取网络配置，远程发送已暂停。请检查 Windows 凭据管理器并重新打开设置。"
                    : "Cannot read network settings. Sending is paused. Check Windows Credential Manager and reopen Settings."
                : Ui.Chinese ? "上次保存中断或代理配置损坏。远程发送已暂停，请重新核对三项服务及代理后保存。"
                    : "Interrupted save or invalid proxy. Sending is paused. Review all three services and the proxy before saving.";
            Reviewed.Visibility = IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            ReviewLabel.Text = Ui.Chinese ? "已核对配置，保存后恢复远程发送" : "I reviewed these settings. Resume sending after saving.";
            Reviewed.Checked += (_, _) => changed();
            Reviewed.Unchecked += (_, _) => changed();
        }
        InitializeProbe();
        RefreshHint();
        Mode.SelectionChanged += (_, _) => { RefreshHint(); changed(); };
        Host.TextChanged += (_, _) => changed();
        Port.TextChanged += (_, _) => changed();
    }

    private void RefreshHint()
    {
        ManualFields.Visibility = IsManual ? Visibility.Visible : Visibility.Collapsed;
        Explanation.Text = (ProxyMode)Mode.SelectedIndex switch
        {
            ProxyMode.Manual => Ui.Chinese
                ? "只填主机和端口，例如 127.0.0.1 和 7890。暂不支持代理认证。代理可见目标主机，连接失败不会自动直连。"
                : "Enter a host and port, e.g. 127.0.0.1 and 7890. No proxy authentication. The proxy sees the destination host. No fallback to direct.",
            ProxyMode.System => Ui.Chinese ? "使用 .NET 默认代理，可能受环境变量或系统绕过规则影响而直连。"
                : "Use the .NET default proxy. Environment variables or system bypass rules may select a direct connection.",
            _ => Ui.Chinese ? "不使用代理。保存后，新请求使用此设置。" : "No proxy. Changes apply to new requests after saving."
        };
    }

    private bool IsManual => Mode.SelectedIndex == (int)ProxyMode.Manual;
    internal bool Confirmed => Reviewed.IsChecked == true;
    internal RemoteProxy Value => new((ProxyMode)Mode.SelectedIndex, IsManual ? Host.Text.Trim() : "",
        IsManual && int.TryParse(Port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : 0,
        (ProxyOverride)Ocr.SelectedIndex, (ProxyOverride)Translation.SelectedIndex, (ProxyOverride)Upload.SelectedIndex);

    internal bool Changed => Confirmed || Value != draft.Proxy;

    internal string Route(ServiceKind kind)
    {
        if (draft.NeedsReview && !Confirmed) return Ui.Chinese ? "暂停发送" : "Sending paused";
        var value = Value;
        try
        {
            return value.Resolve(kind switch
            {
                ServiceKind.RemoteOcr => value.Ocr,
                ServiceKind.RemoteTranslation => value.Translation,
                ServiceKind.MicroBin => value.Upload,
                _ => throw new ArgumentException()
            }) switch { ProxyMode.System => SystemMode, ProxyMode.Manual => Manual, _ => Direct };
        }
        catch (ArgumentException) { return Ui.Chinese ? "请检查代理" : "Check proxy"; }
    }
}
