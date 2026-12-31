using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class LocalTranslationRetryTests
{
    [Theory]
    [InlineData("zh-CN", "cancel")]
    [InlineData("en-US", "timeout")]
    [InlineData("zh-CN", "error")]
    [InlineData("en-US", "invalid")]
    [InlineData("en-US", "blank")]
    public Task FailedRetryPreservesTheExactSelectionUntilSuccess(string language, string failure) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var writes = new List<string>();
        var window = new TranslationWindow(new() { Model = "local" }, "source") { CopyText = writes.Add };
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            string selection = failure == "blank" ? "  " : " 译文\r\n😀 ";
            string original = "A" + selection + "B";
            Wait(window.SendAsync(_ => Task.FromResult(original)));
            window.Result.Select(1, selection.Length);
            window.Input.Select(0, 3);
            var pending = window.SendAsync(token => reply.Task.WaitAsync(token));
            string previous = Ui.Chinese ? "上次译文" : "Previous translation";
            Assert.Equal(previous, window.ResultLabel.Content);
            Assert.Equal(original, window.Result.Text);
            Assert.Equal(selection, window.Result.SelectedText);
            Assert.False(window.Result.IsEnabled);
            Assert.False(window.Copy.IsEnabled);
            Assert.False(window.Remote.IsEnabled);
            Assert.False(window.Options.IsEnabled);
            Assert.False(window.Send.IsEnabled);
            Assert.True(window.Input.IsReadOnly);
            Assert.True(window.Cancel.IsEnabled);
            Assert.Contains("127.0.0.1:11434", window.Status.Text);
            Assert.True(window.SendAsync(_ => reply.Task).IsCompletedSuccessfully);
            Click(window.Copy);
            Assert.Empty(writes);
            Click(window.CopySource);
            Assert.Equal("sou", Assert.Single(writes));
            Assert.Contains("127.0.0.1:11434", window.Status.Text);

            if (failure == "cancel") Click(window.Cancel);
            else if (failure == "blank") reply.SetResult(" \r\n");
            else reply.SetException(failure switch
            {
                "timeout" => new TimeoutException(),
                "invalid" => new ArgumentException(),
                _ => new InvalidOperationException()
            });
            Wait(pending);
            Assert.Equal(failure switch
            {
                "cancel" => Ui.RequestCancelled,
                "timeout" => Ui.TranslationTimedOut,
                "invalid" => Ui.CheckTheModelBytesAndSource,
                _ => Ui.TranslationFailedCheckTheLocalModel
            }, window.Status.Text);
            Assert.True(window.Result.IsEnabled);
            Assert.True(window.Copy.IsEnabled);
            Assert.True(window.Remote.IsEnabled);
            Assert.True(window.Options.IsEnabled);
            Assert.True(window.Send.IsEnabled);
            Assert.False(window.Input.IsReadOnly);
            Assert.False(window.Cancel.IsEnabled);
            Assert.Equal(original, window.Result.Text);
            Assert.Equal(selection, window.Result.SelectedText);
            Click(window.Copy);
            Assert.Equal(["sou", selection], writes);
            Assert.Equal(previous, window.ResultLabel.Content);

            // Even an identical successful response replaces the old selection.
            string next = failure == "blank" ? original : "updated";
            Wait(window.SendAsync(_ => Task.FromResult(next)));
            Assert.Equal(Ui.TranslationComplete, window.Status.Text);
            Assert.Equal(Ui.Translation, window.ResultLabel.Content);
            Assert.Empty(window.Result.SelectedText);
            Assert.Equal(Ui.CopyTranslation, window.Copy.Content);
            Click(window.Copy);
            Assert.Equal(["sou", selection, next], writes);
        }
        finally
        {
            reply.TrySetCanceled();
            window.Close();
        }
    });

    [Fact]
    public Task OnlySuccessUpdatesSettingsAndEachEditInvalidatesTheResult() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var settings = new TranslationOptions();
        var window = new TranslationWindow(settings, "source") { CopyText = _ => Assert.Fail() };
        try
        {
            window.Port.Text = "4321";
            window.Model.Text = " local ";
            window.TargetLanguage.SelectedIndex = 2;
            Wait(window.SendAsync(_ => Task.FromResult("")));
            Assert.Equal(("", 11434, 0), (settings.Model, settings.Port, settings.Target));
            CheckUnavailable();

            foreach (var edit in new Action[]
            {
                () => window.Input.Text = "changed",
                () => window.TargetLanguage.SelectedIndex = 3,
                () => window.Model.Text = "other",
                () => window.Port.Text = "1234"
            })
            {
                var reviewed = (window.Model.Text.Trim(), int.Parse(window.Port.Text), window.TargetLanguage.SelectedIndex);
                Wait(window.SendAsync(_ => Task.FromResult("translation")));
                Assert.True(window.Copy.IsEnabled);
                window.Result.Select(1, 2);
                edit();
                CheckUnavailable();
                Assert.Equal(reviewed, (settings.Model, settings.Port, settings.Target));
            }

            void CheckUnavailable()
            {
                Assert.Equal(Ui.Translation, window.ResultLabel.Content);
                Assert.Empty(window.Result.Text);
                Assert.False(window.Copy.IsEnabled);
                Click(window.Copy);
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("cancel")]
    [InlineData("edit")]
    [InlineData("close")]
    public Task LateReplyCannotChangeTheWindowOrSettings(string action) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var settings = new TranslationOptions { Model = "first" };
        var window = new TranslationWindow(settings, "source") { CopyText = _ => Assert.Fail() };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            window.Model.Text = "pending";
            var pending = window.SendAsync(async _ =>
            {
                started.SetResult();
                string result = await reply.Task;
                finished.SetResult();
                return result;
            });
            Wait(started.Task);
            if (action == "close") window.Close();
            else if (action == "edit") window.Input.Text = "";
            else Click(window.Cancel);
            Wait(pending);
            Assert.Empty(window.Result.Text);
            Assert.Equal("first", settings.Model);
            Click(window.Copy);
            if (action == "cancel")
            {
                window.Model.Text = "new";
                Wait(window.SendAsync(_ => Task.FromResult("new result")));
                window.Result.Select(0, 3);
            }
            if (action == "edit") Assert.False(window.Send.IsEnabled);
            string status = window.Status.Text;
            reply.SetResult("late");
            Wait(finished.Task);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(status, window.Status.Text);
            Assert.Equal(action == "cancel" ? "new" : "first", settings.Model);
            Assert.Equal(action == "cancel" ? "new result" : "", window.Result.Text);
            Assert.Equal(action == "cancel" ? "new" : "", window.Result.SelectedText);
        }
        finally
        {
            reply.TrySetCanceled();
            window.Close();
        }
    });

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Wait(Task task)
    {
        StaThread.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }
}
