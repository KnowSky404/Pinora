using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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
        Assert.Equal("译文", await LocalTranslation.Translate(4321, "test", source, "Japanese", default, stub));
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
                LocalTranslation.Translate(port, model, text, target, default, stub));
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
                LocalTranslation.Translate(1234, "test", "source", "English", default, stub));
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
            LocalTranslation.Translate(1234, "test", "source", "English", cancellation.Token, stub));
    }
}
