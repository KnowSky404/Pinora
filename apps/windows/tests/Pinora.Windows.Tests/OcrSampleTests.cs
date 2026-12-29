using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class OcrSampleTests
{
    private sealed class Pending : HttpMessageHandler
    {
        internal int Calls;
        internal readonly TaskCompletionSource<string> Body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<string> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Body.SetResult(await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage { Content = new StringContent(await Reply.Task.WaitAsync(token)) };
        }
    }

    [Fact]
    public Task SimulatedTestCannotUseASavedKey() => StaThread.Run(() =>
    {
        var window = new RemoteWindow(new Whiteboard(32, 32, false).Create(), "", slots: new LoadSlots());
        using var request = new Pending();
        try
        {
            window.Show();
            window.Address.Text = "https://example.invalid/v1";
            window.Model.Text = "vision";
            window.Saved.IsChecked = true;
            int prompts = 0, routes = 0;
            var run = window.SimulateTest(request, () => { routes++; return new RemoteProxy(); },
                _ => { prompts++; return false; });
            Assert.True(run.IsCompletedSuccessfully);
            Assert.Equal((0, 0), (prompts, routes));
            Assert.False(request.Body.Task.IsCompleted);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("match")]
    [InlineData("mismatch")]
    [InlineData("offline")]
    [InlineData("cancel")]
    [InlineData("changed")]
    [InlineData("decline")]
    [InlineData("close")]
    public Task TestingTheModelPreservesOnlyTheCurrentRecognition(string outcome) => StaThread.Run(() =>
    {
        var source = new Whiteboard(64, 40, false).Create();
        var window = new RemoteWindow(source, "", slots: new LoadSlots());
        using var request = new Pending();
        try
        {
            window.Show();
            window.Address.Text = "https://example.invalid/v1";
            window.Secret.Password = "synthetic-key";
            window.Model.Text = "vision";
            window.Result.Text = "previous result";
            window.Result.Select(9, 6);
            window.Copy.IsEnabled = true;
            string notice = window.Notice.Text, code = "";
            var run = window.Dispatcher.InvokeAsync<Task>(() => window.SimulateTest(request, () => new RemoteProxy(), prompt =>
            {
                code = Regex.Match(prompt, "PINORA [0-9]{6}").Value;
                return outcome != "decline";
            })).Task.Unwrap();

            StaThread.Until(() => request.Body.Task.IsCompleted || run.IsCompleted);
            var during = (window.Result.Text, window.Result.SelectedText);
            Assert.NotEmpty(code);
            if (outcome == "decline") Assert.False(request.Body.Task.IsCompleted);
            else
            {
                Assert.False(run.IsCompleted);
                var sample = Assert.IsAssignableFrom<BitmapSource>(window.Picture.Source);
                Assert.NotSame(source, sample);
                Assert.Equal(Ui.Chinese ? "仅发送测试样图" : "Sending the generated sample only", window.Notice.Text);
                using var body = JsonDocument.Parse(request.Body.Task.GetAwaiter().GetResult());
                var png = body.RootElement.GetProperty("messages")[1].GetProperty("content")[1]
                    .GetProperty("image_url").GetProperty("url").GetString()!;
                Assert.Equal("data:image/png;base64," + Convert.ToBase64String(RemoteEndpoint.Png(sample)), png);
                Assert.DoesNotContain("previous result", body.RootElement.ToString());
                if (outcome == "cancel")
                    window.Cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (outcome == "changed") window.Model.Text = "other";
                if (outcome == "close") window.Close();
                string answer = outcome == "mismatch" ? "other" : code;
                if (outcome == "offline") request.Reply.SetException(new HttpRequestException());
                else request.Reply.SetResult(JsonSerializer.Serialize(new
                {
                    choices = new[] { new { finish_reason = "stop", message = new { content = answer } } }
                }));
            }

            StaThread.Until(() => run.IsCompleted);
            Assert.True(run.IsCompletedSuccessfully);
            Assert.Equal(outcome == "decline" ? 0 : 1, request.Calls);
            Assert.Equal(("previous result", "result"), during);
            if (outcome == "close")
            {
                Assert.False(window.IsVisible);
                Assert.Empty(window.Secret.Password);
                Assert.Empty(window.Result.Text);
                Assert.False(window.Copy.IsEnabled);
                return;
            }
            Assert.Same(source, window.Picture.Source);
            Assert.Equal(notice, window.Notice.Text);
            Assert.True(window.Send.IsEnabled && window.SampleButton.IsEnabled);
            Assert.False(window.Cancel.IsEnabled);
            if (outcome == "changed")
            {
                Assert.Equal(Ui.CheckTheServiceAndContentBefore, window.Status.Text);
                Assert.Empty(window.Result.Text);
                Assert.False(window.Copy.IsEnabled);
                return;
            }
            Assert.Equal("previous result", window.Result.Text);
            Assert.Equal("result", window.Result.SelectedText);
            Assert.True(window.Copy.IsEnabled);
            Assert.Contains(outcome switch
            {
                "match" => Ui.Chinese ? "测试通过" : "Test passed",
                "mismatch" => Ui.Chinese ? "不匹配" : "mismatch",
                "offline" => Ui.Chinese ? "连接失败" : "Connection failed",
                _ => Ui.Cancelled
            }, window.Status.Text);

            if (outcome == "match") window.Address.Text = "https://other.invalid/v1";
            else window.Secret.Password = "changed-key";
            Assert.Empty(window.Result.Text);
            Assert.False(window.Copy.IsEnabled);
        }
        finally { if (window.IsVisible) window.Close(); }
    });
}
