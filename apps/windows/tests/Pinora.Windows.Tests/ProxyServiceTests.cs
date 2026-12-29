using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ProxyServiceTests
{
    // Keep every dial (including any accidental fallback) inside the test process.
    private sealed class Proxy : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2? certificate;
        internal RemoteProxy Settings { get; }
        internal int Dials { get; private set; }

        internal Proxy(ProxyMode mode)
        {
            listener.Start();
            if (mode == ProxyMode.Https) certificate = ProxyTls.Certificate("proxy.invalid");
            Settings = new(mode, "proxy.invalid", ((IPEndPoint)listener.LocalEndpoint).Port,
                Updates: ProxyOverride.Inherit, User: certificate == null ? "" : "synthetic");
        }

        internal RemoteRoute Route(ServiceKind kind) => RemoteRoute.Read(kind, () => Settings);

        internal SocketsHttpHandler Handler(RemoteRoute? route, X509Certificate2? service)
        {
            static string Read(ManualProxy _) => "proxy-password";
            var handler = route?.Handler(Read) ?? RemoteRoute.UpdateHandler(Settings, Read);
            ProxyTls.Trust(handler, certificate, service);
            handler.ConnectCallback = async (context, token) =>
            {
                Dials++;
                Assert.Equal(new DnsEndPoint(Settings.Host, Settings.Port), context.DnsEndPoint);
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(listener.LocalEndpoint, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            };
            return handler;
        }

        internal async Task<SslStream> Tunnel(string host, CancellationToken token, string? agent = null)
        {
            var socket = await listener.AcceptSocketAsync(token);
            Stream stream = new NetworkStream(socket, ownsSocket: true);
            try
            {
                if (certificate == null)
                {
                    await Socks5RouteTests.ReadConnect(stream, host, 443, token);
                    await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, token);
                }
                else
                {
                    var outer = new SslStream(stream);
                    stream = outer;
                    await outer.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
                    Assert.True(await HttpsProxyTests.Connect(outer, host, HttpsProxyTests.Scenario.Success, token, agent));
                }
                return new SslStream(stream);
            }
            catch { stream.Dispose(); throw; }
        }

        public void Dispose()
        {
            listener.Dispose();
            certificate?.Dispose();
        }
    }

    [Theory]
    [InlineData(ProxyMode.Socks5, "service.invalid", true)]
    [InlineData(ProxyMode.Https, "service.invalid", true)]
    [InlineData(ProxyMode.Socks5, "other.invalid", true)]
    [InlineData(ProxyMode.Socks5, "service.invalid", false)]
    public async Task ProxyTunnelPreservesTheHttpsDestinationAndCertificateChecks(ProxyMode mode, string name, bool trusted)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = lifetime.Token;
        using var certificate = ProxyTls.Certificate(name);
        using var proxy = new Proxy(mode);
        var route = proxy.Route(ServiceKind.RemoteOcr);
        using var handler = proxy.Handler(route, trusted ? certificate : null);
        var probe = ConnectionProbe.Check(new(route.Kind, "https://service.invalid/path/"), route, token, handler);
        using var tls = await proxy.Tunnel("service.invalid", token);
        var handshake = tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
        if (!trusted || name != "service.invalid")
        {
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => probe);
            Assert.Equal(HttpRequestError.SecureConnectionError, error.HttpRequestError);
            // The server may observe a rejected handshake or a close immediately after it.
            try { await handshake; }
            catch (Exception e) when (e is AuthenticationException or IOException) { }
            return;
        }
        await handshake;
        using var reader = new StreamReader(tls);
        Assert.Equal("HEAD /path/ HTTP/1.1", await reader.ReadLineAsync(token));
        Assert.Equal("Host: service.invalid", await reader.ReadLineAsync(token));
        Assert.Equal("", await reader.ReadLineAsync(token));
        await tls.WriteAsync("HTTP/1.1 302 Found\r\nLocation: https://other.invalid/\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token);
        Assert.Equal(HttpStatusCode.Found, await probe);
        Assert.Equal(1, proxy.Dials);
    }

    [Theory]
    [InlineData(ProxyMode.Socks5)]
    [InlineData(ProxyMode.Https)]
    public async Task UpdatesUseTheChosenProxyWithoutServiceCredentials(ProxyMode mode)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = lifetime.Token;
        using var certificate = ProxyTls.Certificate("api.github.com");
        using var proxy = new Proxy(mode);
        using var client = new HttpClient(proxy.Handler(null, certificate));
        var check = ReleaseCheck.Check(client, "0.10.0", token);
        // .NET includes the public client identifier on CONNECT as well as the GitHub GET.
        using var tls = await proxy.Tunnel("api.github.com", token, "Pinora");
        await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
        using var reader = new StreamReader(tls);
        Assert.Equal("GET /repos/KnowSky404/Pinora/releases?per_page=100&page=1 HTTP/1.1", await reader.ReadLineAsync(token));
        var expected = new HashSet<string> { "Host: api.github.com", "User-Agent: Pinora", "Accept: application/vnd.github+json" };
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line) Assert.True(expected.Remove(line));
        Assert.Empty(expected);
        await tls.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n[]"u8.ToArray(), token);
        Assert.Null(await check);
        Assert.Equal(1, proxy.Dials);
    }

    [Theory]
    [InlineData(ProxyMode.Socks5)]
    [InlineData(ProxyMode.Https)]
    public async Task MicroBinLogsInThroughEachTunnelButOnlyUploadsOnceAfterAnInterruptedCheck(ProxyMode mode)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = lifetime.Token;
        using var certificate = ProxyTls.Certificate("service.invalid");
        using var proxy = new Proxy(mode);
        var route = proxy.Route(ServiceKind.MicroBin);
        var bin = new MicroBin("https://service.invalid/", "admin");
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10];

        for (int attempt = 0; attempt < 3; attempt++)
        {
            bool retry = attempt != 0;
            using var handler = proxy.Handler(route, certificate);
            var send = bin.Send("synthetic", retry ? null : png, token, handler, route);
            using var tls = await proxy.Tunnel("service.invalid", token);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
            // Latin-1 maps one byte to one char, including the multipart PNG bytes.
            using var reader = new StreamReader(tls, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
            await ExpectRequest(reader, "POST /admin/", token);
            await tls.WriteAsync("HTTP/1.1 200 OK\r\nSet-Cookie: microbin_admin_session=test; Secure\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token);
            if (!retry)
            {
                await ExpectRequest(reader, "POST /upload", token);
                await tls.WriteAsync("HTTP/1.1 303 See Other\r\nLocation: /upload/sample\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token);
            }
            await ExpectRequest(reader, "GET /file/sample", token);
            if (!retry)
            {
                await tls.WriteAsync("HTTP/1.1 503 Unavailable\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token);
                var error = await Assert.ThrowsAsync<HttpRequestException>(() => send);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
                Assert.NotNull(bin.Receipt);
                continue;
            }
            // An attachment can contain these bytes somewhere other than at its start.
            string range = attempt == 1 ? "8-15" : "0-7";
            var headers = $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {range}/42\r\nContent-Length: 8\r\n\r\n";
            await tls.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
            await tls.WriteAsync(png, token);
            if (attempt == 1)
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => send);
                Assert.NotNull(bin.Receipt);
                continue;
            }
            Assert.Equal(new Uri("https://service.invalid/file/sample"), await send);
        }
        Assert.Equal(3, proxy.Dials);
    }

    private static async Task ExpectRequest(StreamReader reader, string request, CancellationToken token)
    {
        Assert.Equal(request + " HTTP/1.1", await reader.ReadLineAsync(token));
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
        {
            var pair = line.Split(": ", 2);
            headers.Add(pair[0], pair[1]);
        }
        Assert.Equal("service.invalid", headers["Host"]);
        Assert.Equal("Basic " + Convert.ToBase64String("admin:synthetic"u8), headers["Authorization"]);
        Assert.False(headers.ContainsKey("Proxy-Authorization"));
        if (request == "POST /admin/") Assert.False(headers.ContainsKey("Cookie"));
        else Assert.Equal("microbin_admin_session=test", headers["Cookie"]);
        if (request == "GET /file/sample")
        {
            Assert.Equal("bytes=0-7", headers["Range"]);
            return;
        }
        int size = int.Parse(headers["Content-Length"], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(size, 1, 4096);
        Assert.Equal(size, await reader.ReadBlockAsync(new char[size], token));
    }
}
