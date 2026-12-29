using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

public partial class ProxySettings
{
    private static readonly ServiceKind[] Online = [ServiceKind.RemoteOcr, ServiceKind.RemoteTranslation, ServiceKind.MicroBin];
    private CancellationTokenSource? probing;
    private ServiceKind SelectedKind => Online[ProbeService.SelectedIndex];

    private void InitializeProbe()
    {
        ProbeService.ItemsSource = new[] { Ui.RemoteOCR, Ui.RemoteTranslation, "MicroBin" };
        ProbeService.SelectedIndex = Math.Max(0, Array.FindIndex(Online, kind => draft.Profile(kind) != null));
        ProbeService.SelectionChanged += (_, _) => InvalidateProbe();
        ProbeButton.Click += async (_, _) =>
        {
            if (probing != null)
            {
                probing.Cancel();
                ProbeButton.IsEnabled = false;
                return;
            }
            await RunProbe(message => MessageBox.Show(Window.GetWindow(this), message, ProbeLabel.Text,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
                (profile, route, token) => ConnectionProbe.Check(profile, route, token));
        };
        Unloaded += (_, _) => InvalidateProbe();
        InvalidateProbe();
    }

    private string TestLabel => Ui.Chinese ? "测试连接" : "Test connection";

    private static string ProfileSuffix(ProfileSlot? slot, ProfileEntry? entry) =>
        slot == null || entry == null || slot.Kind == ServiceKind.MicroBin
            ? "" : " · " + ProfileLabels.Title(slot, entry.Name);

    internal void InvalidateProbe()
    {
        var previous = probing;
        probing = null;
        previous?.Cancel();
        ProbeButton.Content = TestLabel;
        var slot = ProbeService.SelectedIndex >= 0 ? draft.Selected(SelectedKind) : null;
        var entry = slot == null ? null : draft.Entry(slot);
        ProbeLabel.Text = (Ui.Chinese ? "测试服务连接" : "Test service connection") + ProfileSuffix(slot, entry);
        bool blocked = slot != null && !draft.CanPreview(slot);
        ProbeButton.IsEnabled = !blocked && entry != null;
        ProbeStatus.Text = blocked
            ? Ui.Chinese ? "请先核对并保存配置，再重新打开设置。" : "Review and save, then reopen Settings."
            : ProbeButton.IsEnabled
                ? Ui.Chinese ? "按当前草稿测试，不发送业务数据或服务凭据。" : "Tests the draft without content or service credentials."
                : Ui.Chinese ? "请先在「服务配置」中配置此服务。" : "Configure this service in Profiles first.";
    }

    internal async Task RunProbe(Func<string, bool> confirm,
        Func<ServiceProfile, RemoteRoute, CancellationToken, Task<HttpStatusCode>> check)
    {
        if (probing != null || !ProbeButton.IsEnabled) return;
        var slot = draft.Selected(SelectedKind);
        if (draft.Entry(slot) is not { } entry) return;
        var profile = entry.Profile;
        var proxy = Value;
        RemoteRoute route;
        Uri target;
        try
        {
            route = RemoteRoute.Read(profile.Kind, () => proxy);
            target = ConnectionProbe.Target(profile);
        }
        catch (Exception e) when (e is RouteUnavailableException or ArgumentException)
        {
            ProbeStatus.Text = Ui.Chinese ? "请检查代理主机、端口、账户和服务地址。" : "Check the proxy host, port, account and service URL.";
            return;
        }
        string prompt = Ui.Chinese
            ? "向以下地址发送 HEAD 请求？使用当前草稿，不保存更改。不发送服务凭据、截图或文字，不跟随重定向。"
            : "Send a HEAD request using this draft without saving? No service credentials, images, text or redirects.";
        using var source = new CancellationTokenSource();
        probing = source;
        try
        {
            string service = ProbeService.SelectedItem + ProfileSuffix(slot, entry);
            if (!confirm($"{service}\n{target.AbsoluteUri}\n{TransferSummary.Route(route)}\n{prompt}") ||
                source.IsCancellationRequested)
            {
                if (probing == source) ProbeStatus.Text = Ui.Chinese ? "已取消，未发送请求。" : "Cancelled. No request sent.";
                return;
            }
            ProbeButton.Content = Ui.Chinese ? "取消测试" : "Cancel test";
            ProbeStatus.Text = Ui.Chinese ? "正在连接…" : "Connecting…";
            var start = Stopwatch.GetTimestamp();
            RemoteDiagnostic result;
            try
            {
                await Task.Run(() => draft.VerifyProbe(slot), source.Token);
                source.Token.ThrowIfCancellationRequested();
                var code = await check(profile, route, source.Token);
                source.Token.ThrowIfCancellationRequested();
                result = RemoteDiagnostic.Response(code);
            }
            catch (Exception error)
            {
                result = RemoteDiagnostic.Failure(error, source.IsCancellationRequested);
            }
            CaptureDiagnostics.Session.Record(RemoteStage.Probe, result, Stopwatch.GetElapsedTime(start));
            if (probing == source)
                ProbeStatus.Text = TransferSummary.ProbeResult(result, route);
        }
        finally
        {
            if (probing == source)
            {
                probing = null;
                ProbeButton.IsEnabled = true;
                ProbeButton.Content = TestLabel;
            }
        }
    }
}
