using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private CancellationTokenSource? updateRequest;
    private readonly Func<bool?, LoginStartupState> changeLoginStartup;
    private readonly Func<string, UpdateChannel, RemoteProxy, CancellationToken, Task<ReleaseCheck.Match?>> checkRelease;
    private RemoteProxy? updateProxy;
    private int connectionRead;
    private ReleaseCheck.Match? matchedRelease;
    private bool readingStartup;
    private bool closed;
    private static string RunningVersion { get; } = typeof(PreferencesWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2)[0];

    private void InitializeSystemAndAbout()
    {
        BrandTitle.FontSize = ShellIdentity.Preview ? 18 : 21;
        PreviewEdition.Text = Ui.Chinese ? "预览版" : "Preview";
        PreviewEdition.Visibility = ShellIdentity.Preview ? Visibility.Visible : Visibility.Collapsed;
        StartupScope.Text = Ui.Chinese ? "登录启动的更改立即生效。取消设置不会还原此开关。"
            : "Startup changes take effect immediately. Cancel won’t undo them.";
        AutomationProperties.SetHelpText(StartupToggle, StartupScope.Text);
        ProductVersion.Text = $"{Ui.VersionLabel} {RunningVersion}";
        InitializeChannels();
        InitializeDiagnostics();
        noticeTimer.Tick += (_, _) => HideNotice();
        Closed += (_, _) =>
        {
            closed = true;
            noticeTimer.Stop();
            serviceReads.Cancel();
            serviceReads.Dispose();
            network?.InvalidateProbe();
            updateRequest?.Cancel();
            updateRequest = null;
        };
        SystemPage.Selected += async (_, _) => await RefreshStartup();
        Activated += async (_, _) =>
        {
            if (SystemPage.IsSelected) await RefreshStartup();
        };
    }

    private sealed record ChannelOption(UpdateChannel Value, string Label);
    private UpdateChannel initialChannel;

    private static string ChannelDescription(bool preview, bool canChoose)
    {
        if (preview)
            return Ui.Chinese ? "这里只筛选手动检查的结果，保存后记住选择。选「仅正式版」后仍在使用 Pinora 预览版。不会自动安装或迁移数据。"
                : "This filters manual update checks. Save to remember your choice. Choosing “Stable only” keeps you on Pinora Preview. Nothing is installed or migrated automatically.";
        return canChoose
            ? Ui.Chinese ? "按所选渠道手动检查，保存后记住选择。不会自动安装或降级。"
                : "Check the selected channels manually. Save to remember your choice. No automatic installs or downgrades."
            : Ui.Chinese ? "仅手动检查正式版更新，不会自动安装。"
                : "Manual checks only show stable releases. Nothing installs automatically.";
    }

    private void InitializeChannels()
    {
        var installed = WindowsReleaseVersion.Parse(RunningVersion) is { } version
            ? ReleaseChannels.Stage(version) : UpdateChannel.Stable;
        initialChannel = ReleaseChannels.Effective(installed, current.UpdateChannel);
        ChannelCaption.Content = Ui.Chinese ? "更新渠道" : "Update channel";
        ChannelChoice.ItemsSource = ReleaseChannels.Choices(installed).Select(value => new ChannelOption(value, value switch
        {
            UpdateChannel.Alpha => Ui.Chinese ? "正式版、RC、Beta 和 Alpha" : "Stable, RC, Beta and Alpha",
            UpdateChannel.Beta => Ui.Chinese ? "正式版、RC 和 Beta" : "Stable, RC and Beta",
            UpdateChannel.Rc => Ui.Chinese ? "正式版和 RC" : "Stable and RC",
            UpdateChannel.Legacy => Ui.Chinese ? "正式版和旧预览版" : "Stable and legacy previews",
            _ => Ui.Chinese ? "仅正式版" : "Stable only"
        })).ToArray();
        ChannelChoice.SelectedValue = initialChannel;
        ChannelChoice.IsEnabled = ChannelChoice.Items.Count > 1;
        ChannelHint.Text = ChannelDescription(ShellIdentity.Preview, ChannelChoice.IsEnabled);
        AutomationProperties.SetHelpText(ChannelChoice, ChannelHint.Text);
        ChannelChoice.SelectionChanged += (_, _) => InvalidateUpdate();
        AboutPage.Selected += async (_, _) => await RefreshUpdateConnection();
        EditUpdateNetwork.Click += (_, _) =>
        {
            ServicesPage.IsSelected = true;
            ShowProxyPage();
            ServicesPage.Focus();
            FocusUpdateRoute();
        };
    }

    private void FocusUpdateRoute()
    {
        if (network == null || !ProxyTab.IsSelected) return;
        // The newly selected tab may not have attached its controls yet.
        Dispatcher.InvokeAsync(() =>
        {
            if (!closed && ServicesPage.IsSelected && ProxyTab.IsSelected && ServicesPage.IsKeyboardFocusWithin)
                network.Updates.Focus();
        }, DispatcherPriority.Loaded);
    }

    private UpdateChannel SelectedChannel => ChannelChoice.SelectedValue is UpdateChannel channel
        ? channel : UpdateChannel.Stable;

    private UpdateChannel ChannelToSave() => SelectedChannel == initialChannel ? current.UpdateChannel :
        SelectedChannel == UpdateChannel.Legacy ? UpdateChannel.Installed : SelectedChannel;

    internal void ShowAbout()
    {
        AboutPage.IsSelected = true;
        AboutPage.BringIntoView();
    }

    private async Task RefreshStartup(bool? requested = null)
    {
        if (closed || readingStartup) return;
        readingStartup = true;
        StartupToggle.IsEnabled = false;
        LoginStartupState? state;
        try
        {
            state = await Task.Run(() => changeLoginStartup(requested)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or SecurityException or System.IO.IOException)
        {
            state = null;
        }

        await OnWindowDispatcher(() =>
        {
            readingStartup = false;
            if (state == null)
            {
                StartupToggle.IsChecked = null;
                StartupApps.Visibility = Visibility.Collapsed;
                StartupStatus.Text = Ui.CannotManageStartupCheckWindowsPermissions;
                ShowNotice(StartupStatus.Text, persistent: true);
                return;
            }

            StartupToggle.IsChecked = state is LoginStartupState.Registered or LoginStartupState.Blocked;
            StartupToggle.IsEnabled = state is LoginStartupState.Off or LoginStartupState.Registered or LoginStartupState.Blocked;
            StartupApps.Visibility = state == LoginStartupState.Blocked ? Visibility.Visible : Visibility.Collapsed;
            StartupStatus.Text = Ui.StartupState(state.Value);
            if (requested.HasValue && state is LoginStartupState.Off or LoginStartupState.Registered)
                ShowNotice(StartupStatus.Text);
        }).ConfigureAwait(false);
    }

    private async Task OnWindowDispatcher(Action apply)
    {
        var dispatcher = Dispatcher;
        try
        {
            await dispatcher.InvokeAsync(() =>
            {
                if (!closed) apply();
            }).Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            // Dispatcher shutdown can abort a queued completion.
        }
    }

    private async void ChangeStartup(object sender, RoutedEventArgs e) => await RefreshStartup(StartupToggle.IsChecked);
    private void OpenStartupSettings(object sender, RoutedEventArgs e) => OpenLink("ms-settings:startupapps");
    private void OpenReleases(object sender, RoutedEventArgs e) => OpenLink(ReleaseCheck.Page);

    private void OpenMatchedRelease(object sender, RoutedEventArgs e)
    {
        if (matchedRelease is { } match) OpenLink(match.Address);
    }

    private void OpenLink(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { ShowNotice(Ui.CannotOpenLink, persistent: true); }
    }

    private void InvalidateUpdate()
    {
        if (updateRequest != null)
        {
            updateRequest.Cancel();
            updateRequest = null;
            ChannelChoice.IsEnabled = ChannelChoice.Items.Count > 1;
            CheckUpdate.IsEnabled = network?.Changed != true;
        }
        matchedRelease = null;
        MatchedReleaseLink.Visibility = Visibility.Collapsed;
        UpdateStatus.Text = "";
    }

    private RemoteProxy? ReadUpdateProxy(CancellationToken token)
    {
        try { return RemoteProxyStore.Read(remoteSlots, token); }
        catch (InvalidOperationException) { return null; }
    }

    private static string ReviewNetwork => Ui.Chinese ? "请先核对并保存网络设置。" : "Review and save network settings first.";

    private async Task RefreshUpdateConnection()
    {
        if (closed || updateRequest != null) return;
        int revision = ++connectionRead;
        CheckUpdate.IsEnabled = false;
        var token = serviceReads.Token;
        RemoteProxy? saved;
        try { saved = await Task.Run(() => ReadUpdateProxy(token), token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        await OnWindowDispatcher(() =>
        {
            if (revision != connectionRead || !AboutPage.IsSelected) return;
            if (saved != updateProxy || network?.Changed == true) InvalidateUpdate();
            updateProxy = saved;
            if (network?.Changed == true)
                UpdateConnection.Text = Ui.Chinese ? "请保存或取消网络更改后再检查更新。"
                    : "Save or discard network changes before checking for updates.";
            else if (saved == null || remoteDraft?.NeedsReview == true)
                UpdateConnection.Text = ReviewNetwork;
            else
            {
                var mode = saved.Resolve(saved.Updates);
                UpdateConnection.Text = "api.github.com · " + TransferSummary.Connection(mode,
                    usesPassword: mode == ProxyMode.Https && saved.User.Length > 0);
                CheckUpdate.IsEnabled = true;
            }
        }).ConfigureAwait(false);
    }

    private async void CheckForUpdates(object sender, RoutedEventArgs e)
    {
        if (closed || !CheckUpdate.IsEnabled || updateRequest != null ||
            network?.Changed == true || updateProxy is not { } proxy) return;
        InvalidateUpdate();
        using var request = new CancellationTokenSource();
        updateRequest = request;
        var channel = SelectedChannel;
        ChannelChoice.IsEnabled = CheckUpdate.IsEnabled = false;
        if (Notice.Visibility == Visibility.Visible && NoticeText.Text == Ui.UpdateCheckFailed)
            HideNotice();
        UpdateStatus.Text = Ui.CheckingUpdates;

        ReleaseCheck.Match? update = null;
        RemoteDiagnostic? failure = null;
        try
        {
            update = await RequestDeadline.Run(async token =>
            {
                if (ReadUpdateProxy(token) != proxy) throw new RouteUnavailableException(true);
                token.ThrowIfCancellationRequested();
                var result = await checkRelease(RunningVersion, channel, proxy, token).ConfigureAwait(false);
                if (ReadUpdateProxy(token) != proxy) throw new RouteUnavailableException(true);
                return result;
            }, request.Token, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException
            or TimeoutException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
        {
            failure = RemoteDiagnostic.Failure(error);
        }

        await OnWindowDispatcher(() =>
        {
            if (updateRequest != request) return;
            updateRequest = null;
            ChannelChoice.IsEnabled = ChannelChoice.Items.Count > 1;
            CheckUpdate.IsEnabled = true;
            if (failure is { } diagnostic)
            {
                UpdateStatus.Text = "";
                if (diagnostic.Outcome == RemoteOutcome.Configuration)
                {
                    CheckUpdate.IsEnabled = false;
                    UpdateConnection.Text = ReviewNetwork;
                    return;
                }
                if (diagnostic.Outcome is RemoteOutcome.ProxyAuth or RemoteOutcome.ProxyPassword or RemoteOutcome.Tunnel
                    or RemoteOutcome.Certificate or RemoteOutcome.Dns or RemoteOutcome.Timeout or RemoteOutcome.Connection)
                    UpdateStatus.Text = TransferSummary.Explain(diagnostic, proxy.Resolve(proxy.Updates));
                ShowNotice(Ui.UpdateCheckFailed, persistent: true);
                return;
            }
            matchedRelease = update;
            MatchedReleaseLink.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateStatus.Text = update == null
                ? Ui.Chinese ? "所选渠道暂无更新。" : "No newer release in the selected channels."
                : $"{Ui.UpdateAvailable} {update.Version}";
            if (update?.SeparateInstall == true)
                UpdateStatus.Text += Ui.Chinese ? "\n需单独安装。设置和数据不会自动迁移。"
                    : "\nSeparate installation required. Settings and data won’t migrate automatically.";
        }).ConfigureAwait(false);
    }

    private void ShowNotice(string message, bool persistent = false)
    {
        noticeTimer.Stop();
        Notice.BeginAnimation(OpacityProperty, null);
        Notice.Opacity = 1;
        NoticeText.Text = message;
        Notice.Visibility = Visibility.Visible;
        if (!persistent) noticeTimer.Start();
    }

    private void DismissNotice(object sender, RoutedEventArgs e) => HideNotice();

    private void HideNotice()
    {
        noticeTimer.Stop();
        if (!SystemParameters.ClientAreaAnimation)
        {
            Notice.Visibility = Visibility.Collapsed;
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
        fade.Completed += (_, _) => Notice.Visibility = Visibility.Collapsed;
        Notice.BeginAnimation(OpacityProperty, fade);
    }
}
