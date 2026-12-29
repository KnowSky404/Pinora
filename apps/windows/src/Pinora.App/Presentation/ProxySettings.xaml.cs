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
    private readonly RemoteSettingsDraft draft;

    internal ProxySettings(RemoteSettingsDraft draft, Action changed)
    {
        this.draft = draft;
        InitializeComponent();
        var proxy = draft.Proxy;
        DefaultLabel.Text = Ui.Chinese ? "远程服务默认连接" : "Default connection for remote services";
        Mode.ItemsSource = new[]
        {
            Direct, SystemMode,
            Ui.Chinese ? "手动 HTTP 代理" : "Manual HTTP proxy",
            Ui.Chinese ? "手动 SOCKS5 代理" : "Manual SOCKS5 proxy"
        };
        Mode.SelectedIndex = (int)proxy.Mode;
        HostLabel.Text = Ui.Chinese ? "代理主机" : "Proxy host";
        PortLabel.Text = Ui.Chinese ? "端口" : "Port";
        Host.Text = proxy.Host;
        Port.Text = proxy.Port == 0 ? "" : proxy.Port.ToString(CultureInfo.InvariantCulture);
        OverridesLabel.Text = Ui.Chinese ? "按服务调整" : "Per-service overrides";
        UpdatesLabel.Text = Ui.Chinese ? "检查更新（GitHub）" : "Check for updates (GitHub)";
        foreach (var (box, value) in new[]
            { (Ocr, proxy.Ocr), (Translation, proxy.Translation), (Upload, proxy.Upload), (Updates, proxy.Updates) })
        {
            box.ItemsSource = new[] { Ui.Chinese ? "继承默认" : "Inherit default", Direct, SystemMode };
            box.SelectedIndex = (int)value;
            box.SelectionChanged += (_, _) => changed();
        }

        Updates.SelectionChanged += (_, _) => RefreshScope();

        if (draft.NeedsReview)
        {
            Warning.Visibility = Visibility.Visible;
            IsEnabled = !draft.NetworkUnavailable;
            Warning.Text = draft.NetworkUnavailable
                ? Ui.Chinese ? "无法读取网络配置，远程发送已暂停。请检查 Windows 凭据管理器并重新打开设置。"
                    : "Cannot read network settings. Sending is paused. Check Windows Credential Manager and reopen Settings."
                : Ui.Chinese ? "上次保存中断或代理配置损坏。远程发送已暂停，请重新核对各项服务及网络设置后保存。"
                    : "Interrupted save or invalid proxy. Sending is paused. Review all services and network settings before saving.";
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
        RefreshScope();
        ManualFields.Visibility = IsManual ? Visibility.Visible : Visibility.Collapsed;
        Explanation.Text = (ProxyMode)Mode.SelectedIndex switch
        {
            ProxyMode.Http => Ui.Chinese
                ? "只填主机和端口，例如 127.0.0.1 和 7890。暂不支持代理认证。代理可见目标主机，连接失败不会自动直连。"
                : "Enter a host and port, e.g. 127.0.0.1 and 7890. No proxy authentication. The proxy sees the destination host. No fallback to direct.",
            ProxyMode.Socks5 => Ui.Chinese
                ? "仅支持无认证的 SOCKS5。代理解析目标域名，可见目标主机和端口。代理自身的域名可能在本机解析。连接失败不会自动直连。"
                : "SOCKS5 without authentication only. The proxy resolves destination names and sees the target host and port. The proxy’s own name may resolve locally. No fallback to direct.",
            ProxyMode.System => Ui.Chinese ? "使用 .NET 默认代理，可能受环境变量或系统绕过规则影响而直连。"
                : "Use the .NET default proxy. Environment variables or system bypass rules may select a direct connection.",
            _ => Ui.Chinese ? "不使用代理。保存后，新请求使用此设置。" : "No proxy. Changes apply to new requests after saving."
        };
    }

    private void RefreshScope()
    {
        var inherit = Updates.SelectedIndex == (int)ProxyOverride.Inherit;
        Scope.Text = Ui.Chinese
            ? (inherit ? $"继承的连接方式为「{Mode.SelectedItem}」。" : "") +
              "请先保存或取消网络更改，再到「关于」检查更新。本机翻译始终直连，浏览器设置不受影响。"
            : (inherit ? $"Inherited connection: {Mode.SelectedItem}. " : "") +
              "Save or discard network changes before checking for updates in About. Local translation is always direct. Browser settings are unaffected.";
    }

    private bool IsManual => RemoteProxy.IsManual((ProxyMode)Mode.SelectedIndex);
    internal bool Confirmed => Reviewed.IsChecked == true;
    internal RemoteProxy Value => new((ProxyMode)Mode.SelectedIndex, IsManual ? Host.Text.Trim() : "",
        IsManual && int.TryParse(Port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : 0,
        (ProxyOverride)Ocr.SelectedIndex, (ProxyOverride)Translation.SelectedIndex, (ProxyOverride)Upload.SelectedIndex,
        (ProxyOverride)Updates.SelectedIndex);

    internal bool Changed => Confirmed || Value != draft.Proxy;

    internal string Route(ServiceKind kind)
    {
        if (draft.NeedsReview && !Confirmed) return Ui.Chinese ? "暂停发送" : "Sending paused";
        var value = Value;
        try
        {
            var mode = value.Resolve(kind switch
            {
                ServiceKind.RemoteOcr => value.Ocr,
                ServiceKind.RemoteTranslation => value.Translation,
                ServiceKind.MicroBin => value.Upload,
                _ => throw new ArgumentException()
            });
            return (string)Mode.Items[(int)mode];
        }
        catch (ArgumentException) { return Ui.Chinese ? "请检查代理" : "Check proxy"; }
    }
}
