using System.IO;
using System.Net;
using System.Net.Http;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Capture diagnostics")]
public sealed class RemoteDiagnosticTests
{
    private static RemoteRoute Direct => RemoteRoute.Read(ServiceKind.RemoteTranslation, () => new RemoteProxy());

    [Theory]
    [InlineData(401)]
    [InlineData(404)]
    [InlineData(405)]
    [InlineData(407)]
    [InlineData(429)]
    [InlineData(503)]
    public void AProbeNeverReportsBusinessSuccess(int code)
    {
        var result = RemoteDiagnostic.Response((HttpStatusCode)code);
        string hint = TransferSummary.ProbeResult(result, Direct);
        Assert.Contains($"HTTP {code}", hint);
        if (code != 407) Assert.Contains(Ui.Chinese ? "未验证" : "not tested", hint);
        else Assert.Equal(RemoteOutcome.ProxyAuth, result.Outcome);
    }

    [Fact]
    public void ProxyTunnelRejectionIsNotReportedAsServiceReachability()
    {
        var error = new HttpRequestException(HttpRequestError.ProxyTunnelError, "private", null, HttpStatusCode.Forbidden);
        var result = RemoteDiagnostic.Failure(error);
        Assert.Equal(RemoteOutcome.Tunnel, result.Outcome);
        var message = TransferSummary.ProbeResult(result, Direct);
        Assert.Contains("403", message);
        Assert.DoesNotContain(Ui.Chinese ? "收到响应" : "Response received", message);
        Assert.DoesNotContain("private", message);
    }

    [Fact]
    public void Socks5ConsentNamesTheProxyButFailureDoesNotEchoItOrClaimAnHttpStatus()
    {
        var proxy = new RemoteProxy(ProxyMode.Socks5, "private.invalid", 1080);
        var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => proxy);
        string consent = TransferSummary.Route(route);
        Assert.Contains("SOCKS5", consent);
        Assert.Contains("private.invalid:1080", consent);
        var error = new HttpRequestException(HttpRequestError.ProxyTunnelError, proxy.Host);
        var hint = TransferSummary.ProbeResult(RemoteDiagnostic.Failure(error), route);
        Assert.Equal(hint, TransferSummary.RouteFailure(error, route));
        Assert.Contains("SOCKS5", hint);
        Assert.DoesNotContain("407", hint);
        Assert.DoesNotContain(proxy.Host, hint);
    }

    [Fact]
    public void ProxyLoginIsDisclosedBeforeSendingAndFailuresNeverRevealTheAccount()
    {
        var proxy = new RemoteProxy(ProxyMode.Https, "private.invalid", 443, User: "synthetic-account");
        var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => proxy);
        string consent = TransferSummary.Route(route);
        Assert.Contains("HTTPS", consent);
        Assert.Contains("Basic", consent);
        Assert.DoesNotContain(proxy.User, consent);
        var denied = TransferSummary.ProbeResult(RemoteDiagnostic.Response(HttpStatusCode.ProxyAuthenticationRequired), route);
        Assert.Contains("407", denied);
        Assert.Contains("Basic", denied);
        var failure = RemoteDiagnostic.Failure(new ProxyPasswordException());
        Assert.Equal(RemoteOutcome.ProxyPassword, failure.Outcome);
        var hint = TransferSummary.ProbeResult(failure, route);
        Assert.Contains(Ui.Chinese ? "代理密码" : "Proxy password", hint);
        foreach (string message in new[] { denied, hint, failure.Summary(RemoteStage.Probe, TimeSpan.Zero) })
        {
            Assert.DoesNotContain(proxy.User, message);
            Assert.DoesNotContain(proxy.Host, message);
        }
    }

    [Fact]
    public void DiagnosticsRequireOptInAndNeverEchoTransportData()
    {
        using var log = new CaptureDiagnostics();
        const string sensitive = "https://secret.invalid/private?token=hidden key=pass sample-text";
        var error = new HttpRequestException(HttpRequestError.SecureConnectionError, sensitive);
        var result = RemoteDiagnostic.Failure(error);
        Assert.Equal(RemoteOutcome.Certificate, result.Outcome);
        Assert.DoesNotContain("secret", TransferSummary.RouteFailure(error, Direct)!);
        log.Record(RemoteStage.TranslationSample, result, TimeSpan.Zero);
        Assert.Empty(log.Snapshot());
        log.Recording = true;
        log.Record(RemoteStage.TranslationSample, result, TimeSpan.FromSeconds(3));
        log.Record(RemoteStage.Upload, RemoteDiagnostic.Failure(new HttpRequestException(sensitive, null,
            HttpStatusCode.TooManyRequests)), TimeSpan.FromSeconds(23));
        log.Recording = false;
        log.Record(RemoteStage.Attachment, result, TimeSpan.Zero);
        var file = Path.GetTempFileName();
        try
        {
            var entries = log.Snapshot();
            Assert.Equal(2, entries.Length);
            Assert.Throws<IOException>(() => CaptureDiagnostics.Export(new(file), "test", entries));
            Assert.Empty(File.ReadAllBytes(file));
            CaptureDiagnostics.Export(new(file, Overwrite: true), "test", entries);
            var export = File.ReadAllText(file);
            Assert.Contains("stage=TranslationSample outcome=Certificate duration=1-5s", export);
            Assert.Contains("stage=Upload outcome=HttpError duration=ge15s http=429", export);
            foreach (var marker in sensitive.Split(' ')) Assert.DoesNotContain(marker, export);
        }
        finally { File.Delete(file); }
    }

    private sealed class Refuse : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                { ReasonPhrase = "private", Content = new StringContent("private") });
    }

    [Fact]
    public async Task ModelAndUploadErrorsKeepStatusButDiscardTheServerMessage()
    {
        var model = await Assert.ThrowsAsync<HttpRequestException>(() => ModelClient.Remote(
            new RemoteEndpoint("https://example.invalid/"), "key", "model", "source", "English",
            null, default, new Refuse()));
        var service = new MicroBin("https://example.invalid/", "");
        var upload = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.Send("", [137, 80, 78, 71, 13, 10, 26, 10], default, new Refuse()));
        foreach (var error in new[] { model, upload })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
            Assert.DoesNotContain("private", error.Message);
            Assert.Contains("401", TransferSummary.RouteFailure(error, Direct)!);
        }
        Assert.Equal(Ui.UploadStatusUnknownCheckTheServer, TransferSummary.UploadFailure(service));
    }
}
