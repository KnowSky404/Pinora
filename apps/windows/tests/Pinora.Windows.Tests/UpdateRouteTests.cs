using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class UpdateRouteTests
{
    [Fact]
    public void UpdatesDefaultToSystemAndCanOverrideManualServices()
    {
        var settings = new RemoteProxy(ProxyMode.Manual, "127.0.0.1", 8080, Ocr: ProxyOverride.Direct);
        using var system = RemoteRoute.UpdateHandler(settings);
        using var direct = RemoteRoute.UpdateHandler(settings with { Updates = ProxyOverride.Direct });
        using var manual = RemoteRoute.UpdateHandler(settings with { Updates = ProxyOverride.Inherit });
        Assert.True(system.UseProxy);
        Assert.Null(system.Proxy);
        Assert.False(direct.UseProxy);
        Assert.Null(direct.Proxy);
        Assert.True(manual.UseProxy);
        Assert.NotNull(manual.Proxy);
        Assert.False(manual.Proxy.IsBypassed(new Uri("https://localhost/")));
        Assert.Null(manual.Proxy.Credentials);
        foreach (var handler in new[] { system, direct, manual })
        {
            Assert.False(handler.UseCookies);
            Assert.False(handler.AllowAutoRedirect);
            Assert.Null(handler.ActivityHeadersPropagator);
            Assert.Null(handler.Credentials);
            Assert.Equal(TimeSpan.FromSeconds(8), handler.ConnectTimeout);
        }
    }

    [Fact]
    public async Task InvalidProxyBlocksEvenAnExplicitDirectOverride()
    {
        var invalid = new RemoteProxy(ProxyMode.Manual, "127.0.0.1", 0, Updates: ProxyOverride.Direct);
        await Assert.ThrowsAsync<RouteUnavailableException>(() =>
            ReleaseCheck.Check("0.10.0", UpdateChannel.Stable, invalid, new CancellationToken(true)));
    }

    [Fact]
    public async Task RefusedTunnelGetsOneAnonymousConnectAndNoDirectRetry()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var endpoint = (IPEndPoint)proxy.LocalEndpoint;
        var settings = new RemoteProxy(ProxyMode.Manual, "127.0.0.1", endpoint.Port, Updates: ProxyOverride.Inherit);
        using var handler = RemoteRoute.UpdateHandler(settings);
        var attempts = new List<DnsEndPoint>();
        // Count every dial and ensure the test cannot leave loopback, even on regression.
        using var socket = new TcpClient();
        handler.ConnectCallback = async (context, cancellation) =>
        {
            attempts.Add(context.DnsEndPoint);
            await socket.ConnectAsync(endpoint, cancellation);
            return socket.GetStream();
        };
        using var client = new HttpClient(handler);
        var check = ReleaseCheck.Check(client, "0.10.0", token);
        using var connection = await proxy.AcceptTcpClientAsync(token);
        var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        Assert.Equal("CONNECT api.github.com:443 HTTP/1.1", await reader.ReadLineAsync(token));
        while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
            Assert.Contains(header, new[] { "Host: api.github.com:443", "User-Agent: Pinora" });
        await stream.WriteAsync("HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), token);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => check);
        Assert.Equal(HttpRequestError.ProxyTunnelError, error.HttpRequestError);
        Assert.Equal(new DnsEndPoint(settings.Host, settings.Port), Assert.Single(attempts));
    }

    private sealed class Pages(CancellationTokenSource? cancel = null) : HttpMessageHandler
    {
        internal int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal($"https://api.github.com/repos/KnowSky404/Pinora/releases?per_page=100&page={Count}",
                request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Content);
            Assert.Equal("Pinora", request.Headers.UserAgent.ToString());
            Assert.Equal("application/vnd.github+json", request.Headers.Accept.ToString());
            Assert.Equal(["Accept", "User-Agent"], request.Headers.Select(pair => pair.Key).Order());
            cancel?.Cancel();
            string body = Count == 1 ? "[" + string.Join(",", Enumerable.Repeat("""{"draft":true}""", 100)) + "]" :
                """
                [{"tag_name":"windows-preview-v0.12.0-alpha.1","draft":false,"prerelease":true},
                 {"tag_name":"windows-v0.11.0","draft":false,"prerelease":false}]
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task AllPagesUseOnlyPublicMetadataAndRespectTheSelectedChannel()
    {
        using var pages = new Pages();
        using var client = new HttpClient(pages);
        var match = await ReleaseCheck.Check(client, "0.10.0-alpha.1", default, UpdateChannel.Stable);
        Assert.Equal("0.11.0", match?.Version);
        Assert.Equal(2, pages.Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task CancellationStopsBeforeDispatchOrTheNextPage(bool before, int expected)
    {
        using var cancel = new CancellationTokenSource();
        using var pages = new Pages(cancel);
        using var client = new HttpClient(pages);
        if (before) cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReleaseCheck.Check(client, "0.10.0", cancel.Token));
        Assert.Equal(expected, pages.Count);
    }
}
