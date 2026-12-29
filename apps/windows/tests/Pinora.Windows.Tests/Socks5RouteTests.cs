using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class Socks5RouteTests
{
    [Fact]
    public void ChangingOnlyTheProtocolRequiresConsentButDoesNotChangeOverrides()
    {
        var settings = new RemoteProxy(ProxyMode.Socks5, "::1", 1080,
            Translation: ProxyOverride.Direct, Upload: ProxyOverride.System);
        var http = settings with { Mode = ProxyMode.Http };
        var ocr = RemoteRoute.Read(ServiceKind.RemoteOcr, () => settings);
        Assert.Equal(new Uri("socks5://[::1]:1080/"), ocr.ProxyAddress);
        Assert.True(Assert.Throws<RouteUnavailableException>(() => ocr.VerifyConsent(() => http)).Changed);
        using var manual = ocr.Handler();
        Assert.NotNull(manual.Proxy);
        Assert.Null(manual.Proxy.Credentials);
        Assert.False(manual.Proxy.IsBypassed(new Uri("https://localhost/")));
        var translation = RemoteRoute.Read(ServiceKind.RemoteTranslation, () => settings);
        translation.VerifyConsent(() => http);
        using var direct = translation.Handler();
        Assert.False(direct.UseProxy);
        using var upload = RemoteRoute.Read(ServiceKind.MicroBin, () => settings).Handler();
        Assert.True(upload.UseProxy);
        Assert.Null(upload.Proxy);
        using var updates = RemoteRoute.UpdateHandler(settings);
        Assert.True(updates.UseProxy);
        Assert.Null(updates.Proxy);
        using var local = RemoteRoute.Read(ServiceKind.LocalTranslation, () => settings).Handler();
        Assert.False(local.UseProxy);
    }

    private static async Task Expect(Stream stream, byte[] expected, CancellationToken token)
    {
        byte[] actual = new byte[expected.Length];
        await stream.ReadExactlyAsync(actual, token);
        Assert.Equal(expected, actual);
    }

    internal static async Task ReadConnect(Stream stream, string host, int port, CancellationToken token)
    {
        await Expect(stream, [5, 1, 0], token); // Only NO AUTHENTICATION REQUIRED.
        await stream.WriteAsync(new byte[] { 5, 0 }, token);
        byte[] name = Encoding.ASCII.GetBytes(host);
        // ATYP 3 carries the domain to the proxy, followed by the network-order port.
        await Expect(stream, [5, 1, 0, 3, (byte)name.Length, .. name, (byte)(port >> 8), (byte)port], token);
    }

    public enum Purpose { Ocr, Translation, Upload, Probe, Updates }
    public enum Failure { Refused, Authentication, Cancel, Timeout }

    private static async Task Send(Purpose purpose, RemoteRoute? route, SocketsHttpHandler handler, CancellationToken token)
    {
        if (route == null)
        {
            using var client = new HttpClient(handler);
            await ReleaseCheck.Check(client, "0.10.0", token);
            return;
        }
        const string address = "https://service.invalid:8443/private/";
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10];
        if (purpose == Purpose.Probe)
            await ConnectionProbe.Check(new(route.Kind, address), route, token, handler);
        else if (purpose == Purpose.Upload)
            await new MicroBin(address, "").Send("synthetic", png, token, handler, route);
        else
            await ModelClient.Remote(new(address), "synthetic", "model", "text", "English",
                purpose == Purpose.Ocr ? png : null, token, handler, route: route);
    }

    [Theory]
    [InlineData(Purpose.Ocr, Failure.Refused)]
    [InlineData(Purpose.Translation, Failure.Refused)]
    [InlineData(Purpose.Upload, Failure.Refused)]
    [InlineData(Purpose.Probe, Failure.Refused)]
    [InlineData(Purpose.Updates, Failure.Refused)]
    [InlineData(Purpose.Translation, Failure.Authentication)]
    [InlineData(Purpose.Probe, Failure.Cancel)]
    [InlineData(Purpose.Probe, Failure.Timeout)]
    public async Task OnlyOneAnonymousTunnelIsAttempted(Purpose purpose, Failure failure)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var endpoint = (IPEndPoint)proxy.LocalEndpoint;
        var settings = new RemoteProxy(ProxyMode.Socks5, "127.0.0.1", endpoint.Port, Updates: ProxyOverride.Inherit);
        var route = purpose switch
        {
            Purpose.Updates => null,
            Purpose.Translation => RemoteRoute.Read(ServiceKind.RemoteTranslation, () => settings),
            Purpose.Upload => RemoteRoute.Read(ServiceKind.MicroBin, () => settings),
            _ => RemoteRoute.Read(ServiceKind.RemoteOcr, () => settings)
        };
        using var handler = route?.Handler() ?? RemoteRoute.UpdateHandler(settings);
        // Count all attempted destinations, including any fallback. Never leave loopback.
        var attempts = new List<DnsEndPoint>();
        using var socket = new TcpClient();
        handler.ConnectCallback = async (context, cancellation) =>
        {
            attempts.Add(context.DnsEndPoint);
            await socket.ConnectAsync(endpoint, cancellation);
            return socket.GetStream();
        };
        if (failure == Failure.Timeout) handler.ConnectTimeout = TimeSpan.FromSeconds(1);

        var send = Send(purpose, route, handler, cancel.Token);
        using var connection = await proxy.AcceptTcpClientAsync(token);
        var stream = connection.GetStream();
        if (failure == Failure.Authentication)
        {
            await Expect(stream, [5, 1, 0], token);
            await stream.WriteAsync(new byte[] { 5, 2 }, token);
        }
        else
        {
            bool updates = purpose == Purpose.Updates;
            await ReadConnect(stream, updates ? "api.github.com" : "service.invalid", updates ? 443 : 8443, token);
        }

        switch (failure)
        {
            case Failure.Cancel:
                cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
                break;
            case Failure.Timeout:
                // The runtime can surface a timed-out SOCKS read as a failed tunnel.
                var stalled = await Record.ExceptionAsync(() => send);
                Assert.True(stalled is TimeoutException or HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError });
                break;
            default:
                if (failure == Failure.Refused)
                    await stream.WriteAsync(new byte[] { 5, 5, 0, 1, 0, 0, 0, 0, 0, 0 }, token);
                var error = await Assert.ThrowsAsync<HttpRequestException>(() => send);
                Assert.Equal(HttpRequestError.ProxyTunnelError, error.HttpRequestError);
                Assert.False(stream.DataAvailable);
                break;
        }
        Assert.Equal(new DnsEndPoint(settings.Host, settings.Port), Assert.Single(attempts));
    }
}
