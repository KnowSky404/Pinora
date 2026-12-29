using System;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ConnectionProbeUiTests
{
    private static void Wait(Dispatcher dispatcher, Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!task.IsCompleted && DateTime.UtcNow < until)
            dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(task.IsCompletedSuccessfully, task.Exception?.Message);
    }

    // Enter WPF's synchronization context before the first await, as the click handler does.
    private static Task Start(ProxySettings panel, Func<string, bool> confirm,
        Func<ServiceProfile, RemoteRoute, CancellationToken, Task<HttpStatusCode>> transport) =>
        panel.Dispatcher.InvokeAsync<Task>(() => panel.RunProbe(confirm, transport)).Task.Unwrap();

    private static ProxySettings Panel(RemoteSettingsDraftTests.MemorySlots slots)
    {
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(ServiceKind.MicroBin), new("", new(ServiceKind.MicroBin,
            "https://example.invalid/team/upload", User: "private-user")));
        ProxySettings? panel = null;
        panel = new ProxySettings(draft, () => panel!.InvalidateProbe());
        return panel;
    }

    [Fact]
    public Task NamedProbeShowsTheDraftAndRejectsAConcurrentChangeAfterConsent() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var draft = new RemoteSettingsDraft(slots);
        var named = ProfileSlot.For(ServiceKind.RemoteOcr).Last();
        var entry = new ProfileEntry("Spare", new(named.Kind, "https://spare.invalid/v1", "vision"));
        draft.Stage(named, entry);
        draft.Select(named);
        var panel = new ProxySettings(draft, () => { });
        Assert.Contains("2 · Spare", panel.ProbeLabel.Text);
        Assert.DoesNotContain("spare.invalid", panel.ProbeLabel.Text);
        int attempts = 0;
        string? review = null;
        var task = Start(panel, message =>
        {
            review = message;
            slots.Values[named.Key] = named.Encode(entry with { Name = "Concurrent" })!;
            return true;
        }, (_, _, _) => { attempts++; return Task.FromResult(HttpStatusCode.OK); });
        Wait(panel.Dispatcher, task);
        Assert.Contains("2 · Spare", review);
        Assert.Contains("https://spare.invalid/v1", review);
        Assert.DoesNotContain("Concurrent", review);
        Assert.Equal(0, attempts);
        draft.Select(ProfileSlot.For(named.Kind).First());
        panel.InvalidateProbe();
        Assert.DoesNotContain("Spare", panel.ProbeLabel.Text);
        Assert.False(panel.ProbeButton.IsEnabled);
    });

    [Fact]
    public Task DecliningReviewMakesNoRequestAndDoesNotStoreTheDraft() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var panel = Panel(slots);
        panel.Mode.SelectedIndex = 2;
        panel.Host.Text = "127.0.0.1";
        panel.Port.Text = "7890";
        int calls = 0;
        string? review = null;
        var task = Start(panel, message => { review = message; return false; }, (_, _, _) =>
        {
            calls++;
            return Task.FromResult(HttpStatusCode.OK);
        });
        Wait(panel.Dispatcher, task);
        Assert.Contains("https://example.invalid/team/", review);
        Assert.Contains("127.0.0.1:7890", review);
        Assert.DoesNotContain("private-user", review);
        Assert.Equal(0, calls);
        Assert.Empty(slots.Values);
    });

    [Fact]
    public Task ReportsReachabilityOnlyAndClearsResultOnRouteChange() => StaThread.Run(() =>
    {
        var panel = Panel(new());
        var task = Start(panel, _ => true, (_, _, _) => Task.FromResult(HttpStatusCode.MethodNotAllowed));
        Wait(panel.Dispatcher, task);
        Assert.Contains("405", panel.ProbeStatus.Text);
        panel.Mode.SelectedIndex = 1;
        Assert.DoesNotContain("405", panel.ProbeStatus.Text);
        panel.ProbeService.SelectedIndex = 0;
        Assert.False(panel.ProbeButton.IsEnabled);
    });

    [Fact]
    public Task SuppressesLateRepliesAndBlocksChangesToSavedSettingsDuringReview() => StaThread.Run(() =>
    {
        var slots = new RemoteSettingsDraftTests.MemorySlots();
        var panel = Panel(slots);
        var entered = new TaskCompletionSource();
        var response = new TaskCompletionSource<HttpStatusCode>();
        CancellationToken operation = default;
        var task = Start(panel, _ => true, (_, _, token) =>
        {
            operation = token;
            entered.SetResult();
            return response.Task;
        });
        Wait(panel.Dispatcher, entered.Task);
        panel.Upload.SelectedIndex = 1;
        Assert.True(operation.IsCancellationRequested);
        response.SetResult(HttpStatusCode.OK);
        Wait(panel.Dispatcher, task);
        Assert.DoesNotContain("200", panel.ProbeStatus.Text);
        int calls = 0;
        var blocked = Start(panel, _ =>
        {
            slots.Values[RemoteSlot.Pending] = "review";
            return true;
        }, (_, _, _) => { calls++; return Task.FromResult(HttpStatusCode.OK); });
        Wait(panel.Dispatcher, blocked);
        Assert.Equal(0, calls);
        Assert.DoesNotContain("200", panel.ProbeStatus.Text);
    });

    [Fact]
    public Task CancelStopsPendingCheckWithoutDisplayingItsResponse() => StaThread.Run(() =>
    {
        var panel = Panel(new());
        var started = new TaskCompletionSource();
        var check = Start(panel, _ => true, async (_, _, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return HttpStatusCode.OK;
        });
        Wait(panel.Dispatcher, started.Task);
        panel.ProbeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(panel.Dispatcher, check);
        Assert.Equal(Ui.Cancelled, panel.ProbeStatus.Text);
        Assert.True(panel.ProbeButton.IsEnabled);
    });
}
