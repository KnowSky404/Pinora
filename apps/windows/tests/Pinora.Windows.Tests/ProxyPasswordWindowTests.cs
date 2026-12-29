using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ProxyPasswordWindowTests
{
    private static readonly ManualProxy Target = new(new RemoteProxy(ProxyMode.Https, "proxy.invalid", 443, User: "account-42"));
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void WaitForWrite(ProxyPasswordWindow dialog)
    {
        var timeout = DateTime.UtcNow.AddSeconds(5);
        while (!dialog.IsEnabled && DateTime.UtcNow < timeout)
            dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(dialog.IsEnabled);
    }

    [Fact]
    public Task DecliningEitherActionAndClosingNeverWritesOrRetainsTheInput() => StaThread.Run(() =>
    {
        var prompts = new List<string>();
        var dialog = new ProxyPasswordWindow(Target, _ => Assert.Fail(), () => Assert.Fail(),
            text => { prompts.Add(text); return false; });
        try
        {
            dialog.Show();
            dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Same(dialog.SecretLabel, AutomationProperties.GetLabeledBy(dialog.Secret));
            Assert.Empty(dialog.Secret.Password);
            dialog.Secret.Password = "sensitive";
            Click(dialog.SaveButton);
            Click(dialog.ForgetButton);
            Assert.Equal(2, prompts.Count);
            Assert.NotEqual(prompts[0], prompts[1]);
            Assert.All(prompts, text =>
            {
                Assert.Contains("proxy.invalid:443", text);
                Assert.Contains(Target.User, text);
                Assert.DoesNotContain("sensitive", text);
            });
            Assert.False(dialog.Applied);
        }
        finally { dialog.Close(); }
        Assert.Empty(dialog.Secret.Password);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ConfirmedActionRunsOnceOffThreadAndClearsInput(bool remove) => StaThread.Run(() =>
    {
        int confirmations = 0, worker = 0;
        string? saved = null;
        bool deleted = false;
        var dialog = new ProxyPasswordWindow(Target,
            value => { worker = Environment.CurrentManagedThreadId; saved = value; },
            () => { worker = Environment.CurrentManagedThreadId; deleted = true; },
            _ => { confirmations++; return true; });
        try
        {
            dialog.Show();
            dialog.Secret.Password = "sensitive";
            dialog.Dispatcher.InvokeAsync(() =>
            {
                Click(remove ? dialog.ForgetButton : dialog.SaveButton);
                Click(remove ? dialog.SaveButton : dialog.ForgetButton);
            });
            dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            WaitForWrite(dialog);
            Assert.True(dialog.Applied);
            Assert.False(dialog.IsVisible);
            Assert.Equal(1, confirmations);
            Assert.NotEqual(Environment.CurrentManagedThreadId, worker);
            Assert.Equal(remove, deleted);
            Assert.Equal(remove ? null : "sensitive", saved);
            Assert.Empty(dialog.Secret.Password);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    });

    [Fact]
    public Task InvalidInputAndStorageErrorsStayInTheDialogWithNoSensitiveDetails() => StaThread.Run(() =>
    {
        int writes = 0;
        var dialog = new ProxyPasswordWindow(Target, value =>
        {
            writes++;
            throw new IOException($"{Target.Address} {Target.User} {value}");
        }, () => Assert.Fail(), _ => true);
        try
        {
            dialog.Show();
            Click(dialog.SaveButton);
            Assert.Equal(0, writes);
            Assert.NotEmpty(dialog.Status.Text);
            dialog.Secret.Password = "sensitive";
            dialog.Dispatcher.InvokeAsync(() => Click(dialog.SaveButton));
            dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            WaitForWrite(dialog);
            Assert.Equal(1, writes);
            Assert.True(dialog.IsVisible);
            Assert.False(dialog.Applied);
            Assert.Empty(dialog.Secret.Password);
            Assert.NotEmpty(dialog.Status.Text);
            Assert.DoesNotContain("sensitive", dialog.Status.Text);
            Assert.DoesNotContain(Target.Address.Host, dialog.Status.Text);
            Assert.DoesNotContain(Target.User, dialog.Status.Text);
        }
        finally { dialog.Close(); }
    });
}
