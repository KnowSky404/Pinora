using System.IO;
using System.Net;
using System.Net.Http;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ConnectionProbeTests
{
    private static readonly ServiceProfile Ocr = new(ServiceKind.RemoteOcr, "https://example.invalid/v1", "vision");

    private static RemoteRoute Route(ServiceKind kind) => RemoteRoute.Read(kind, () => new());

    private sealed class Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        internal int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return respond(request, token);
        }
    }

    private sealed class UnreadableContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("A HEAD probe must not read a response body.");

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task EachServiceUsesOnlyTheReviewedBaseWithoutCredentials()
    {
        foreach (var profile in new[]
        {
            Ocr,
            new ServiceProfile(ServiceKind.RemoteTranslation, "https://example.invalid/v1/", "text", Target: 1),
            new ServiceProfile(ServiceKind.MicroBin, "https://example.invalid/v1/upload/", User: "admin", AutoCopy: true)
        })
        {
            var reviewed = ConnectionProbe.Target(profile);
            Assert.Equal("https://example.invalid/v1/", reviewed.AbsoluteUri);
            using var transport = new Transport((request, _) =>
            {
                Assert.Equal(HttpMethod.Head, request.Method);
                Assert.Equal(reviewed, request.RequestUri);
                Assert.Null(request.Content);
                Assert.Empty(request.Headers);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnreadableContent() });
            });
            Assert.Equal(HttpStatusCode.OK, await ConnectionProbe.Check(profile, Route(profile.Kind), default, transport));
            Assert.Equal(1, transport.Calls);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    [InlineData(HttpStatusCode.ProxyAuthenticationRequired)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ReturnsStatusWithoutRedirectAuthenticationOrMethodFallback(HttpStatusCode status)
    {
        using var transport = new Transport((request, _) =>
        {
            Assert.Equal(HttpMethod.Head, request.Method);
            var response = new HttpResponseMessage(status);
            response.Headers.Location = new Uri("https://other.invalid/");
            response.Headers.TryAddWithoutValidation("Set-Cookie", "sid=synthetic");
            return Task.FromResult(response);
        });
        Assert.Equal(status, await ConnectionProbe.Check(Ocr, Route(Ocr.Kind), default, transport));
        Assert.Equal(1, transport.Calls);
    }

    [Fact]
    public async Task UnsafeAddressesLocalModelsAndWrongRoutesNeverDispatch()
    {
        using var transport = new Transport((_, _) => throw new InvalidOperationException());
        foreach (var profile in new[]
        {
            Ocr with { Address = "http://example.invalid/" },
            Ocr with { Address = "https://user:password@example.invalid/" },
            Ocr with { Address = "https://example.invalid/?token=synthetic" },
            Ocr with { Address = "https://127.0.0.1/" },
            Ocr with { Kind = ServiceKind.LocalTranslation },
            Ocr with { Kind = (ServiceKind)999 }
        })
            await Assert.ThrowsAsync<ArgumentException>(() => ConnectionProbe.Check(profile, Route(Ocr.Kind), default, transport));
        await Assert.ThrowsAsync<RouteUnavailableException>(() =>
            ConnectionProbe.Check(Ocr, Route(ServiceKind.MicroBin), default, transport));
        Assert.Equal(0, transport.Calls);
    }

    [Fact]
    public async Task PreCancellationMakesNoRequestAndLateResponseCannotWin()
    {
        using var cancellation = new CancellationTokenSource();
        using var transport = new Transport((_, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var route = Route(Ocr.Kind);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConnectionProbe.Check(Ocr, route, new CancellationToken(true), transport));
        Assert.Equal(0, transport.Calls);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConnectionProbe.Check(Ocr, route, cancellation.Token, transport));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, transport.Calls);
    }

    [Fact]
    public async Task DeadlineCoversWaitingForResponseHeaders()
    {
        using var transport = new Transport(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage();
        });
        await Assert.ThrowsAsync<TimeoutException>(() =>
            ConnectionProbe.Check(Ocr, Route(Ocr.Kind), default, transport, TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task ConnectionTimeoutIsNotUserCancellation()
    {
        using var transport = new Transport((_, _) =>
            throw new TaskCanceledException("Connect timeout", new TimeoutException()));
        await Assert.ThrowsAsync<TimeoutException>(() => ConnectionProbe.Check(Ocr, Route(Ocr.Kind), default, transport));
        Assert.Equal(1, transport.Calls);
    }

    [Fact]
    public async Task PreservesTransportFailureForDiagnosticsWithoutRetry()
    {
        var failure = new HttpRequestException(HttpRequestError.SecureConnectionError);
        using var transport = new Transport((_, _) => throw failure);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            ConnectionProbe.Check(Ocr, Route(Ocr.Kind), default, transport));
        Assert.Same(failure, error);
        Assert.Equal(1, transport.Calls);
    }
}
