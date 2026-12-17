using System;
using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private CancellationTokenSource? updateRequest;
    private bool readingStartup;
    private bool closed;
    private static string RunningVersion { get; } = typeof(PreferencesWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2)[0];

    private void InitializeSystemAndAbout()
    {
        ProductVersion.Text = $"{Ui.VersionLabel} {RunningVersion}";
        noticeTimer.Tick += (_, _) => HideNotice();
        Closed += (_, _) =>
        {
            closed = true;
            noticeTimer.Stop();
            updateRequest?.Cancel();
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
        try
        {
            var state = await Task.Run(() => LoginStartup.Change(requested));
            if (closed) return;
            StartupToggle.IsChecked = state is LoginStartupState.Registered or LoginStartupState.Blocked;
            StartupToggle.IsEnabled = state is LoginStartupState.Off or LoginStartupState.Registered or LoginStartupState.Blocked;
            StartupApps.Visibility = state == LoginStartupState.Blocked ? Visibility.Visible : Visibility.Collapsed;
            StartupStatus.Text = Ui.StartupState(state);
            if (requested.HasValue && state is LoginStartupState.Off or LoginStartupState.Registered)
                ShowNotice(StartupStatus.Text);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or SecurityException or System.IO.IOException)
        {
            if (closed) return;
            StartupToggle.IsChecked = null;
            StartupApps.Visibility = Visibility.Collapsed;
            StartupStatus.Text = Ui.CannotManageStartupCheckWindowsPermissions;
            ShowNotice(StartupStatus.Text, persistent: true);
        }
        finally { readingStartup = false; }
    }

    private async void ChangeStartup(object sender, RoutedEventArgs e) => await RefreshStartup(StartupToggle.IsChecked);
    private void OpenStartupSettings(object sender, RoutedEventArgs e) => OpenLink("ms-settings:startupapps");
    private void OpenReleases(object sender, RoutedEventArgs e) => OpenLink(ReleaseCheck.Page);

    private void OpenLink(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { ShowNotice(Ui.CannotOpenLink, persistent: true); }
    }

    private async void CheckForUpdates(object sender, RoutedEventArgs e)
    {
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        updateRequest = request;
        CheckUpdate.IsEnabled = false;
        if (Notice.Visibility == Visibility.Visible && NoticeText.Text == Ui.UpdateCheckFailed)
            HideNotice();
        UpdateStatus.Text = Ui.CheckingUpdates;
        try
        {
            string? update = await ReleaseCheck.Check(RunningVersion, request.Token);
            if (!closed)
                UpdateStatus.Text = update == null ? Ui.NoUpdate : $"{Ui.UpdateAvailable} {update}";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
        {
            if (!closed)
            {
                UpdateStatus.Text = "";
                ShowNotice(Ui.UpdateCheckFailed, persistent: true);
            }
        }
        finally
        {
            updateRequest = null;
            if (!closed) CheckUpdate.IsEnabled = true;
        }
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
