using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class RemoteRouteTests
{
    private static RemoteProxy Manual(int port) => new(ProxyMode.Manual, "127.0.0.1", port);
    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    [Fact]
    public void EachPurposeResolvesIndependentlyAndLoopbackNeverReadsSettings()
    {
        var settings = Manual(80) with { Translation = ProxyOverride.System, Upload = ProxyOverride.Direct };
        var local = RemoteRoute.Read(ServiceKind.LocalTranslation, () => throw new InvalidOperationException());
        using var direct = local.Handler();
        Assert.False(direct.UseProxy);
        var ocr = RemoteRoute.Read(ServiceKind.RemoteOcr, () => settings);
        using var manual = ocr.Handler();
        Assert.True(manual.UseProxy);
        Assert.Contains("127.0.0.1:80", TransferSummary.Route(ocr));
        Assert.NotNull(manual.Proxy);
        Assert.False(manual.Proxy.IsBypassed(new Uri("https://intranet/")));
        Assert.Null(manual.Proxy.Credentials);
        Assert.False(manual.AllowAutoRedirect);
        Assert.False(manual.UseCookies);
        Assert.Null(manual.ActivityHeadersPropagator);
        Assert.Equal(TimeSpan.FromSeconds(8), manual.ConnectTimeout);
        using var system = RemoteRoute.Read(ServiceKind.RemoteTranslation, () => settings).Handler();
        Assert.True(system.UseProxy);
        Assert.Null(system.Proxy);
        using var upload = RemoteRoute.Read(ServiceKind.MicroBin, () => settings).Handler();
        Assert.False(upload.UseProxy);
    }

    [Fact]
    public void MissingConsentDamagedSettingsAndChangedRoutesBlockDispatch()
    {
        const ServiceKind kind = ServiceKind.RemoteOcr;
        var original = Manual(8080);
        var confirmed = RemoteRoute.Read(kind, () => original);
        confirmed.VerifyConsent(() => original with { Translation = ProxyOverride.Direct });
        Assert.Throws<RouteUnavailableException>(() => RemoteEndpoint.Client(kind, null, null));
        Assert.Throws<RouteUnavailableException>(() => RemoteEndpoint.Client(ServiceKind.MicroBin, confirmed, null));
        Assert.Throws<RouteUnavailableException>(() => RemoteRoute.Read(kind, () => Manual(0)));
        Assert.Throws<RouteUnavailableException>(() => confirmed.VerifyConsent(() => throw new InvalidOperationException()));
        foreach (var replacement in new[] { Manual(8081), new RemoteProxy(), new RemoteProxy(ProxyMode.System) })
            Assert.True(Assert.Throws<RouteUnavailableException>(() => confirmed.VerifyConsent(() => replacement)).Changed);
        Assert.Equal(8080, confirmed.ProxyAddress!.Port);
        Assert.DoesNotContain("127.0.0.1", TransferSummary.RouteFailure(new HttpRequestException("127.0.0.1"), confirmed)!);
    }

    private static async Task<string> ReadHeaders(Stream stream, CancellationToken token)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        StringBuilder headers = new();
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line) headers.AppendLine(line);
        return headers.ToString();
    }

    // Seed a valid receipt with an interrupted download. The subsequent receipt check
    // must establish a new tunnel without resending an upload or revealing the file URL.
    private sealed class InterruptedUpload : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Get) throw new HttpRequestException();
            var result = new HttpResponseMessage(HttpStatusCode.SeeOther);
            result.Headers.Location = new Uri("/private/upload/synthetic", UriKind.Relative);
            return Task.FromResult(result);
        }
    }

    [Theory]
    [InlineData("translation")]
    [InlineData("ocr")]
    [InlineData("login")]
    [InlineData("upload")]
    [InlineData("recheck")]
    public async Task RealProxyReceivesOnlyConnectAndNoCredentialsOnRefusal(string purpose)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var kind = purpose switch
        {
            "translation" => ServiceKind.RemoteTranslation,
            "ocr" => ServiceKind.RemoteOcr,
            _ => ServiceKind.MicroBin
        };
        var route = RemoteRoute.Read(kind, () => Manual(Port(proxy)));
        const string address = "https://service.invalid/private/";
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10];
        var service = new MicroBin(address, purpose == "login" ? "admin" : "");
        if (purpose == "recheck")
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => service.Send("", png, token, new InterruptedUpload()));
            Assert.NotNull(service.Receipt);
        }
        Task send = kind == ServiceKind.MicroBin
            ? service.Send("synthetic", purpose == "recheck" ? null : png, token, route: route)
            : ModelClient.Remote(new(address), "synthetic", "model", "source", "English",
                purpose == "ocr" ? png : null, token, route: route);
        using var connection = await proxy.AcceptTcpClientAsync(token);
        var stream = connection.GetStream();
        string headers = await ReadHeaders(stream, token);
        Assert.StartsWith("CONNECT service.invalid:443 HTTP/1.1", headers);
        Assert.DoesNotContain("Authorization", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cookie", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic", headers);
        Assert.DoesNotContain("private", headers);
        await stream.WriteAsync("HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), token);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => send);
        Assert.Contains("407", TransferSummary.RouteFailure(error, route)!);
        Assert.False(proxy.Pending());
    }

    [Fact]
    public async Task LocalTranslationAlwaysConnectsDirectlyEvenIfPassedARemoteRoute()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        origin.Start();
        var route = RemoteRoute.Read(ServiceKind.RemoteTranslation, () => Manual(Port(proxy)));
        using var client = RemoteEndpoint.Client(ServiceKind.LocalTranslation, route, null);
        var request = client.GetAsync($"http://127.0.0.1:{Port(origin)}/", token);
        using var connection = await origin.AcceptTcpClientAsync(token);
        var stream = connection.GetStream();
        Assert.StartsWith("GET / HTTP/1.1", await ReadHeaders(stream, token));
        await stream.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(), token);
        using var response = await request;
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(proxy.Pending());
    }

    [Fact]
    public async Task UnreachableManualProxyNeverFallsBackToLocalOrigin()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        using var unavailable = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        unavailable.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)unavailable.LocalEndPoint!).Port;
        const ServiceKind kind = ServiceKind.RemoteTranslation;
        var route = RemoteRoute.Read(kind, () => Manual(port));
        using var client = RemoteEndpoint.Client(kind, route, null);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetAsync($"https://127.0.0.1:{Port(origin)}/", timeout.Token));
        Assert.False(origin.Pending());
    }
}
