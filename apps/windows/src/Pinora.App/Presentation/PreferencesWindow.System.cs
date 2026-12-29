using System;
using System.Diagnostics;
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
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private CancellationTokenSource? updateRequest;
    private readonly Func<bool?, LoginStartupState> changeLoginStartup;
    private readonly Func<string, CancellationToken, Task<ReleaseCheck.Match?>> checkRelease;
    private ReleaseCheck.Match? matchedRelease;
    private bool readingStartup;
    private bool closed;
    private static string RunningVersion { get; } = typeof(PreferencesWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2)[0];

    private void InitializeServices()
    {
        ServicesPage.Content = Ui.Chinese ? "远程服务" : "Services";
        ServiceScope.Text = Ui.Chinese
            ? "在服务窗口确认保存或删除后立即生效。取消此处设置不会撤销这些操作。"
            : "Saving or deleting a profile takes effect immediately after confirmation. Cancel here won’t undo it.";
        OcrProfile.Content = Ui.Chinese ? "远程文字识别…" : "Remote OCR…";
        OcrProfileHint.Text = Ui.Chinese ? "设置识别服务地址和模型。" : "Set the recognition service URL and model.";
        UploadProfile.Content = Ui.Chinese ? "MicroBin 图片分享…" : "MicroBin sharing…";
        UploadProfileHint.Text = Ui.Chinese ? "设置上传地址、用户名和回执复制方式。"
            : "Set the upload URL, username and whether to copy the receipt.";
        AutomationProperties.SetHelpText(OcrProfile, OcrProfileHint.Text);
        AutomationProperties.SetHelpText(UploadProfile, UploadProfileHint.Text);
        OcrProfile.Click += (_, _) => new RemoteProfileSettingsWindow(ServiceKind.RemoteOcr) { Owner = this }.ShowDialog();
        UploadProfile.Click += (_, _) => new RemoteProfileSettingsWindow(ServiceKind.MicroBin) { Owner = this }.ShowDialog();
    }

    private void InitializeSystemAndAbout()
    {
        StartupScope.Text = Ui.Chinese ? "登录启动的更改立即生效。取消设置不会还原此开关。"
            : "Startup changes take effect immediately. Cancel won’t undo them.";
        AutomationProperties.SetHelpText(StartupToggle, StartupScope.Text);
        ProductVersion.Text = $"{Ui.VersionLabel} {RunningVersion}";
        InitializeDiagnostics();
        noticeTimer.Tick += (_, _) => HideNotice();
        Closed += (_, _) =>
        {
            closed = true;
            noticeTimer.Stop();
            updateRequest?.Cancel();
            updateRequest = null;
        };
        SystemPage.Selected += async (_, _) => await RefreshStartup();
        Activated += async (_, _) =>
        {
            if (SystemPage.IsSelected) await RefreshStartup();
        };
    }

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

    private async void CheckForUpdates(object sender, RoutedEventArgs e)
    {
        if (closed || updateRequest != null) return;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        updateRequest = request;
        CheckUpdate.IsEnabled = false;
        if (Notice.Visibility == Visibility.Visible && NoticeText.Text == Ui.UpdateCheckFailed)
            HideNotice();
        matchedRelease = null;
        MatchedReleaseLink.Visibility = Visibility.Collapsed;
        UpdateStatus.Text = Ui.CheckingUpdates;

        ReleaseCheck.Match? update = null;
        bool failed = false;
        try
        {
            update = await checkRelease(RunningVersion, request.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
        {
            failed = true;
        }

        await OnWindowDispatcher(() =>
        {
            updateRequest = null;
            CheckUpdate.IsEnabled = true;
            if (failed)
            {
                UpdateStatus.Text = "";
                ShowNotice(Ui.UpdateCheckFailed, persistent: true);
            }
            else
            {
                matchedRelease = update;
                MatchedReleaseLink.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
                UpdateStatus.Text = update == null ? Ui.NoUpdate : $"{Ui.UpdateAvailable} {update.Version}";
            }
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
