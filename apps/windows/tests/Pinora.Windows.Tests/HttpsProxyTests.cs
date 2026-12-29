using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class HttpsProxyTests
{
    private static readonly RemoteProxy Settings = new(ProxyMode.Https, "proxy.invalid", 8443,
        Translation: ProxyOverride.Direct, Upload: ProxyOverride.System, User: "synthetic");
    private static string NeverRead(ManualProxy proxy) => throw new InvalidOperationException();

    [Fact]
    public void ConsentIncludesTheEffectiveProxyAccountOnly()
    {
        var ocr = RemoteRoute.Read(ServiceKind.RemoteOcr, () => Settings);
        Assert.True(ocr.UsesProxyPassword);
        Assert.Equal(new Uri("https://proxy.invalid:8443/"), ocr.ProxyAddress);
        ocr.VerifyConsent(() => Settings with { Updates = ProxyOverride.Inherit });
        foreach (var change in new[] { Settings with { User = "" }, Settings with { User = "Synthetic" },
            Settings with { Host = "other.invalid" }, Settings with { Port = 8444 } })
            Assert.True(Assert.Throws<RouteUnavailableException>(() => ocr.VerifyConsent(() => change)).Changed);

        foreach (var kind in new[] { ServiceKind.LocalTranslation, ServiceKind.RemoteTranslation, ServiceKind.MicroBin })
        {
            var route = RemoteRoute.Read(kind, () => Settings);
            Assert.False(route.UsesProxyPassword);
            route.VerifyConsent(() => Settings with { User = "other" });
            using var handler = route.Handler(NeverRead);
            Assert.Null(handler.Proxy);
        }
        using var updates = RemoteRoute.UpdateHandler(Settings, NeverRead);
        Assert.Null(updates.Proxy);
        foreach (var mode in new[] { ProxyMode.Http, ProxyMode.Socks5, ProxyMode.Https })
        {
            var anonymous = Settings with { Mode = mode, User = "" };
            var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => anonymous);
            Assert.False(route.UsesProxyPassword);
            using var handler = route.Handler(NeverRead);
            Assert.NotNull(handler.Proxy);
            Assert.Null(handler.Proxy.Credentials);
        }
    }

    [Fact]
    public void ServiceAndUpdateHandlersEachReadOnceAndOwnIndependentBasicCredentials()
    {
        int reads = 0;
        string Read(ManualProxy proxy)
        {
            Assert.Equal(new ManualProxy(Settings), proxy);
            return $"synthetic-{++reads}";
        }
        var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => Settings);
        using var first = route.Handler(Read);
        using var next = RemoteRoute.UpdateHandler(Settings with { Updates = ProxyOverride.Inherit }, Read);
        var address = route.ProxyAddress!;
        Assert.Equal("synthetic-1", first.Proxy!.Credentials!.GetCredential(address, "Basic")!.Password);
        Assert.Equal("synthetic-2", next.Proxy!.Credentials!.GetCredential(address, "Basic")!.Password);
        Assert.Equal(2, reads);
        foreach (var handler in new[] { first, next })
        {
            Assert.Null(handler.Credentials);
            Assert.False(handler.Proxy!.IsBypassed(new Uri("https://localhost/")));
            var cache = Assert.IsType<CredentialCache>(handler.Proxy.Credentials);
            Assert.Null(cache.GetCredential(address, "Negotiate"));
            Assert.Null(cache.GetCredential(new Uri("https://service.invalid:8443/"), "Basic"));
            Assert.Null(cache.GetCredential(new Uri("https://proxy.invalid:8444/"), "Basic"));
            Assert.Null(cache.GetCredential(new Uri("http://proxy.invalid:8443/"), "Basic"));
        }
    }

    [Fact]
    public void MissingOrMalformedPasswordsFailBeforeCreatingAClient()
    {
        var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => Settings);
        Assert.Throws<ProxyPasswordException>(() => route.Handler(_ => throw new Win32Exception(1168)));
        Assert.Throws<ProxyPasswordException>(() => route.Handler(_ => ""));
        Assert.Throws<ProxyPasswordException>(() =>
            RemoteRoute.UpdateHandler(Settings with { Updates = ProxyOverride.Inherit }, _ => "invalid\n"));
    }

    public enum Scenario { Success, Open, NoChallenge, Anonymous, Rejected, Unsupported, Cancel, ProxyName, ProxyTrust, ServiceName, ServiceTrust }

    [Theory]
    [InlineData(Scenario.Success)]
    [InlineData(Scenario.Open)]
    [InlineData(Scenario.NoChallenge)]
    [InlineData(Scenario.Anonymous)]
    [InlineData(Scenario.Rejected)]
    [InlineData(Scenario.Unsupported)]
    [InlineData(Scenario.Cancel)]
    [InlineData(Scenario.ProxyName)]
    [InlineData(Scenario.ProxyTrust)]
    [InlineData(Scenario.ServiceName)]
    [InlineData(Scenario.ServiceTrust)]
    public async Task OnlyTheIntendedPeerReceivesEachCredential(Scenario scenario)
    {
        using var proxy = ProxyTls.Certificate("proxy.invalid");
        using var service = ProxyTls.Certificate("service.invalid");
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = lifetime.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        bool anonymous = scenario is Scenario.Open or Scenario.Anonymous;
        var settings = Settings with { Port = endpoint.Port, User = anonymous ? "" : Settings.User };
        var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => settings);
        int reads = 0;
        using var handler = route.Handler(_ => { reads++; return "proxy-password"; });
        ProxyTls.Trust(handler, scenario == Scenario.ProxyTrust ? null : proxy, scenario == Scenario.ServiceTrust ? null : service);
        using var socket = new TcpClient();
        var attempts = new List<DnsEndPoint>();
        handler.ConnectCallback = async (context, cancellation) =>
        {
            attempts.Add(context.DnsEndPoint);
            await socket.ConnectAsync(endpoint, cancellation);
            return socket.GetStream();
        };

        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://service.invalid/private");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "service-secret");
        var send = client.SendAsync(request, token);
        using var peer = await listener.AcceptTcpClientAsync(token);
        using var outer = new SslStream(peer.GetStream());
        bool badProxy = scenario is Scenario.ProxyName or Scenario.ProxyTrust;
        await Handshake(outer, scenario == Scenario.ProxyName ? service : proxy, badProxy, token);
        if (!badProxy && await Connect(outer, "service.invalid", scenario, token))
            await Respond(outer, scenario, scenario == Scenario.ServiceName ? proxy : service, token);

        if (scenario is Scenario.Success or Scenario.Open or Scenario.NoChallenge)
        {
            using var response = await send;
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        else if (scenario == Scenario.Cancel)
        {
            lifetime.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
        }
        else
        {
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => send);
            if (badProxy || scenario is Scenario.ServiceName or Scenario.ServiceTrust)
                Assert.Equal(HttpRequestError.SecureConnectionError, error.HttpRequestError);
            else
            {
                Assert.Equal(HttpRequestError.ProxyTunnelError, error.HttpRequestError);
                Assert.Equal(HttpStatusCode.ProxyAuthenticationRequired, error.StatusCode);
            }
        }
        Assert.Equal(anonymous ? 0 : 1, reads);
        Assert.Equal(new DnsEndPoint(settings.Host, settings.Port), Assert.Single(attempts));
    }

    internal static async Task<bool> Connect(SslStream outer, string host, Scenario scenario, CancellationToken token, string? agent = null)
    {
        string authority = $"{host}:443";
        string connect = $"CONNECT {authority} HTTP/1.1";
        await Expect(outer, connect, authority, null, token, agent);
        if (scenario is not (Scenario.Open or Scenario.NoChallenge))
        {
            string scheme = scenario == Scenario.Unsupported ? "Bearer" : "Basic";
            var challenge = Encoding.ASCII.GetBytes("HTTP/1.1 407 Proxy Authentication Required\r\n" +
                $"Proxy-Authenticate: {scheme} realm=\"test\"\r\nContent-Length: 0\r\n\r\n");
            await outer.WriteAsync(challenge, token);
            if (scenario is Scenario.Anonymous or Scenario.Unsupported) return false;
            var basic = Convert.ToBase64String("synthetic:proxy-password"u8);
            await Expect(outer, connect, authority, $"Proxy-Authorization: Basic {basic}", token, agent);
            if (scenario == Scenario.Cancel) return false;
            if (scenario == Scenario.Rejected)
            {
                await outer.WriteAsync(challenge, token);
                return false;
            }
        }
        await outer.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), token);
        return true;
    }

    private static async Task Respond(SslStream outer, Scenario scenario, X509Certificate2 service, CancellationToken token)
    {
        using var inner = new SslStream(outer, leaveInnerStreamOpen: true);
        bool rejected = scenario is Scenario.ServiceName or Scenario.ServiceTrust;
        await Handshake(inner, service, rejected, token);
        if (rejected) return;
        await Expect(inner, "GET /private HTTP/1.1", "service.invalid", "Authorization: Bearer service-secret", token);
        await inner.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(), token);
    }

    private static async Task Handshake(SslStream stream, X509Certificate2 certificate, bool rejected, CancellationToken token)
    {
        try
        {
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
            if (rejected) Assert.Equal(0, await stream.ReadAsync(new byte[1], token));
        }
        catch (Exception e) when (rejected && e is AuthenticationException or IOException) { }
    }

    private static async Task Expect(Stream stream, string first, string host, string? auth, CancellationToken token, string? agent = null)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        Assert.Equal(first, await reader.ReadLineAsync(token));
        var expected = new HashSet<string> { $"Host: {host}" };
        if (auth != null) expected.Add(auth);
        if (agent != null) expected.Add($"User-Agent: {agent}");
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            Assert.True(expected.Remove(line), line.Split(':')[0]);
        Assert.Empty(expected);
    }
}
