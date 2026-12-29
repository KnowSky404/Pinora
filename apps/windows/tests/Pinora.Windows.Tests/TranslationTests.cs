using Pinora.Platform.Windows;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class TranslationTests
{
    private const string Success = """{"choices":[{"finish_reason":"stop","message":{"content":"译文"}}]}""";

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return send(request, token);
        }
    }

    [Fact]
    public Task PrefillRequiresExplicitSendAndInvalidSettingsAreNotRetained() => StaThread.Run(() =>
    {
        TranslationOptions options = new();
        var window = new TranslationWindow(options, "test");
        try
        {
            window.Show();
            Assert.Equal("test", window.Input.Text);
            Assert.False(window.Cancel.IsEnabled);
            Assert.False(window.Copy.IsEnabled);
            window.Model.Text = "test";
            window.Port.Text = "0";
            window.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("65535", window.Status.Text);
            Assert.Empty(options.Model);
            Assert.Equal(11434, options.Port);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public async Task OnlySendsReviewedTextToLoopback()
    {
        const string source = "译一下\n\"quoted\"";
        var stub = new Stub(async (request, token) =>
        {
            Assert.Equal("http://127.0.0.1:4321/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            var bytes = await request.Content.ReadAsByteArrayAsync(token);
            Assert.Equal(bytes.LongLength, request.Content.Headers.ContentLength);
            using var json = JsonDocument.Parse(bytes);
            var root = json.RootElement;
            Assert.Equal(3, root.EnumerateObject().Count());
            Assert.Equal("test", root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("stream").GetBoolean());
            var messages = root.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Contains("Japanese", messages[0].GetProperty("content").GetString());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            Assert.Equal(source, messages[1].GetProperty("content").GetString());
            return new HttpResponseMessage { Content = new StringContent(Success) };
        });
        Assert.Equal("译文", await ModelClient.Translate(4321, "test", source, "Japanese", default, stub));
        Assert.Equal(1, stub.Calls);
    }

    [Fact]
    public async Task RejectsInvalidArgumentsBeforeConnecting()
    {
        var stub = new Stub((_, _) => throw new InvalidOperationException());
        foreach (var (port, model, text, target) in new[]
        {
            (0, "model", "text", "English"), (65536, "model", "text", "English"),
            (1, "a\rb", "text", "English"), (1, new string('汉', 65), "text", "English"),
            (1, "model", " ", "English"), (1, "model", new string('汉', 11000), "English"),
            (1, "model", "text", "Other")
        })
            await Assert.ThrowsAsync<ArgumentException>(() =>
                ModelClient.Translate(port, model, text, target, default, stub));
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task RejectsRedirectsTruncationAndOversizedContent()
    {
        foreach (var (status, body) in new[]
        {
            (HttpStatusCode.TemporaryRedirect, Success), (HttpStatusCode.OK, "{}"),
            (HttpStatusCode.OK, Success.Replace("stop", "length")),
            (HttpStatusCode.OK, Success.Replace("译文", new string('x', 262145))),
            (HttpStatusCode.OK, Success.PadRight(1024 * 1024 + 1))
        })
        {
            var stub = new Stub((_, _) => Task.FromResult(new HttpResponseMessage(status)
                { Content = new StringContent(body) }));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                ModelClient.Translate(1234, "test", "source", "English", default, stub));
            Assert.Equal(1, stub.Calls);
        }
    }

    [Fact]
    public async Task CancellationDiscardsLateTranslation()
    {
        using var cancellation = new CancellationTokenSource();
        var stub = new Stub((_, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(Success) });
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ModelClient.Translate(1234, "test", "source", "English", cancellation.Token, stub));
    }

    [Fact]
    public void CredentialLifecycleIsScopedToPurposeAndDestination()
    {
        var uri = new Uri($"https://example.invalid/{Guid.NewGuid():N}/v1");
        var secret = new WindowsSecret("test OCR", uri);
        try
        {
            secret.Store("synthetic");
            Assert.Equal("synthetic", secret.Read());
            secret.Store("replacement");
            Assert.Equal("replacement", secret.Read());
            Assert.Throws<Win32Exception>(() => new WindowsSecret("test translation", uri).Read());
            Assert.Throws<Win32Exception>(() => new WindowsSecret("test OCR", new Uri(uri, "v2")).Read());
        }
        finally { secret.Forget(); }
        Assert.Throws<Win32Exception>(() => secret.Read());
    }

    [Fact]
    public Task ChangingDestinationClearsKeyAndConsent() => StaThread.Run(() =>
    {
        var window = new RemoteWindow(null, "text");
        try
        {
            window.Show();
            Assert.Equal("text", window.Input.Text);
            Assert.False(window.Copy.IsEnabled);
            Assert.False(window.Cancel.IsEnabled);
            window.Input.Text = "中文";
            Assert.Contains("6 / 32768", window.Notice.Text);
            window.Input.Select(0, 1);
            Assert.Contains("6 / 32768", window.Notice.Text);
            window.Secret.Password = "unused";
            window.Address.Text = "https://example.invalid/v1";
            Assert.Empty(window.Secret.Password);
            window.Saved.IsChecked = true;
            window.Address.Text += "/more";
            Assert.False(window.Saved.IsChecked);
        }
        finally { window.Close(); }
    });

    [Fact]
    public async Task CancelledPreparationCannotDispatchALateRequest()
    {
        var submission = new ModelSubmission();
        var endpoint = new RemoteEndpoint("https://example.invalid/private/");
        var stub = new Stub((_, _) => throw new InvalidOperationException());
        string status = TransferSummary.ModelFailure(Ui.Cancelled, submission);
        Assert.Contains(Ui.Chinese ? "未提交" : "not submitted", status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ModelClient.Remote(endpoint, "synthetic", "test", "source", "English", null, default, stub, submission));
        Assert.Equal(0, stub.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisconnectAfterDispatchReportsPossibleDeliveryWithoutEchoingData(bool image)
    {
        var submission = new ModelSubmission();
        var endpoint = new RemoteEndpoint("https://example.invalid/private/");
        var stub = new Stub((_, _) => throw new HttpRequestException("private"));
        byte[]? png = image ? [137, 80, 78, 71, 13, 10, 26, 10] : null;
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            ModelClient.Remote(endpoint, "synthetic", "test", "source", "English", png, default, stub, submission));
        Assert.Equal(1, stub.Calls);
        string status = TransferSummary.ModelFailure(Ui.OperationFailed, submission);
        Assert.Contains(Ui.Chinese ? "无法撤回" : "cannot recall", status);
        Assert.DoesNotContain("private", status);
        Assert.DoesNotContain("synthetic", status);
        Assert.DoesNotContain("source", status);
    }

    [Fact]
    public async Task RejectsUnsafeDestinationsAndInvalidPayloadBeforeSending()
    {
        foreach (var address in new[] { "http://example.invalid", "https://name@host", "https://host/a?token",
            "https://host/a#fragment", "https://host/../other", "https://127.0.0.1/v1",
            "https://host/chat/completions/", "https://host/with space", "https://host/%2f" })
            Assert.Throws<ArgumentException>(() => new RemoteEndpoint(address));
        var stub = new Stub((_, _) => throw new InvalidOperationException());
        var service = new RemoteEndpoint("https://example.invalid/v1");
        foreach (string key in new[] { "", "bad key", "line\r\ninjection" })
            await Assert.ThrowsAsync<ArgumentException>(() =>
                ModelClient.Remote(service, key, "test", "source", "English", null, default, stub));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            ModelClient.Remote(service, "test", "test", "", "", [1, 2], default, stub));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ModelClient.Remote(service, "test", "test", "source", "English", null, new(true), stub));
        Assert.Equal(0, stub.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoteRequestSendsOnlyTheChosenContent(bool ocr)
    {
        var endpoint = new RemoteEndpoint("https://example.invalid:9443/api/v1/");
        byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];
        var fake = new Stub(async (request, token) =>
        {
            Assert.Equal("https://example.invalid:9443/api/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer synthetic", request.Headers.Authorization!.ToString());
            string body = await request.Content!.ReadAsStringAsync(token);
            Assert.Equal(ocr, body.Contains("data:image/png;base64," + Convert.ToBase64String(signature)));
            Assert.Equal(!ocr, body.Contains("test-source"));
            Assert.DoesNotContain("synthetic", body);
            return new HttpResponseMessage { Content = new StringContent(Success) };
        });
        Assert.Equal("译文", await ModelClient.Remote(endpoint, "synthetic", "test", "test-source", "English",
            ocr ? signature : null, default, fake));
        Assert.Equal(1, fake.Calls);
    }
}
