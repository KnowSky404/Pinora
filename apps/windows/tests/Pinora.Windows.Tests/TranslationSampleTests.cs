using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class TranslationSampleTests
{
    private const string Source = "private-input";
    private const string Prior = "previous-translation";
    private const string Success = """{"choices":[{"finish_reason":"stop","message":{"content":"any nonempty response"}}]}""";

    private sealed class Transport(string reply = Success) : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        internal string Body { get; private set; } = "";
        internal string? Url { get; private set; }
        internal string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Url = request.RequestUri!.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = await request.Content!.ReadAsStringAsync(token);
            return new HttpResponseMessage { Content = new StringContent(reply) };
        }
    }

    private static RemoteWindow Open()
    {
        var window = new RemoteWindow(null, Source, 5);
        window.Show();
        window.Address.Text = "https://example.invalid/v1";
        window.Secret.Password = "synthetic-key";
        window.Model.Text = "test-model";
        window.Result.Text = Prior;
        window.Copy.IsEnabled = true;
        return window;
    }

    private static void Test(RemoteWindow window, Transport transport, Func<string, bool> confirm,
        Func<RemoteProxy>? read = null)
    {
        var notice = window.Notice.Text;
        var request = window.Dispatcher.InvokeAsync<Task>(() => window.SimulateTest(transport,
            read ?? (() => new RemoteProxy(ProxyMode.Manual, "127.0.0.1", 8080)), confirm)).Task.Unwrap();
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!request.IsCompleted && DateTime.UtcNow < until)
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(request.IsCompletedSuccessfully, request.Exception?.Message);
        Assert.Equal(Source, window.Input.Text);
        Assert.Equal(Prior, window.Result.Text);
        Assert.True(window.Copy.IsEnabled && window.SampleButton.IsEnabled && window.Send.IsEnabled);
        Assert.False(window.Input.IsReadOnly || window.Cancel.IsEnabled);
        Assert.Equal(notice, window.Notice.Text);
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task SeparateConfirmationSendsOnlyTheFixedSampleAndPreservesTheWork(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var window = Open();
        try
        {
            Assert.Equal("TestTranslationSample", AutomationProperties.GetAutomationId(window.SampleButton));
            string cost = Ui.Chinese ? "可能计费" : "Charges may apply";
            Assert.Contains(cost, AutomationProperties.GetHelpText(window.SampleButton));
            var reviews = new List<string>();
            using var refused = new Transport();
            Test(window, refused, prompt => { reviews.Add(prompt); return false; });
            Assert.Equal(0, refused.Calls);
            Assert.Contains(Ui.Cancelled, window.Status.Text);

            using var sent = new Transport();
            Test(window, sent, prompt => { reviews.Add(prompt); return true; });
            Assert.Equal(2, reviews.Count);
            Assert.All(reviews, prompt =>
            {
                Assert.Contains("https://example.invalid/v1/chat/completions", prompt);
                Assert.Contains("127.0.0.1:8080", prompt);
                Assert.Contains("test-model", prompt);
                Assert.Contains(Ui.French, prompt);
                Assert.Contains(TranslationSample.Text, prompt);
                Assert.Contains(cost, prompt);
                Assert.DoesNotContain(Source, prompt);
                Assert.DoesNotContain(Prior, prompt);
                Assert.DoesNotContain("synthetic-key", prompt);
            });
            Assert.Equal(1, sent.Calls);
            Assert.Equal("https://example.invalid/v1/chat/completions", sent.Url);
            Assert.Equal("Bearer synthetic-key", sent.Authorization);
            Assert.DoesNotContain("synthetic-key", sent.Body);
            Assert.DoesNotContain(Source, sent.Body);
            Assert.DoesNotContain(Prior, sent.Body);
            Assert.DoesNotContain("image_url", sent.Body);
            using var body = JsonDocument.Parse(sent.Body);
            var messages = body.RootElement.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Contains("French", messages[0].GetProperty("content").GetString()!);
            Assert.Equal("The blue notebook is on the desk.", messages[1].GetProperty("content").GetString());
            Assert.Contains(Ui.Chinese ? "测试通过" : "test passed", window.Status.Text);
            Assert.DoesNotContain("any nonempty response", window.Status.Text);
            window.Target.SelectedIndex = 2;
            Assert.Equal(Ui.CheckTheServiceAndContentBefore, window.Status.Text);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[{"finish_reason":"stop","message":{"content":"   "}}]}""")]
    [InlineData("""{"choices":[{"finish_reason":"length","message":{"content":"truncated"}}]}""")]
    public Task IncompleteResponseDoesNotPassOrOverwriteTheTranslation(string reply) => StaThread.Run(() =>
    {
        var window = Open();
        try
        {
            using var transport = new Transport(reply);
            Test(window, transport, _ => true);
            Assert.Equal(1, transport.Calls);
            Assert.DoesNotContain(Ui.Chinese ? "测试通过" : "test passed", window.Status.Text);
            Assert.DoesNotContain("truncated", window.Status.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ChangedProxyAfterConsentPreventsSampleDispatch() => StaThread.Run(() =>
    {
        var window = Open();
        try
        {
            using var transport = new Transport();
            var route = new RemoteProxy();
            Test(window, transport, _ => { route = new RemoteProxy(ProxyMode.System); return true; }, () => route);
            Assert.Equal(ProxyMode.System, route.Mode);
            Assert.Equal(0, transport.Calls);
            Assert.DoesNotContain(Ui.Chinese ? "测试通过" : "test passed", window.Status.Text);
        }
        finally { window.Close(); }
    });
}
