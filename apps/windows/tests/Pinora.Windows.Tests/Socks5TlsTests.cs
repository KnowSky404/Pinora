using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class Socks5TlsTests
{
    private static X509Certificate2 Certificate(string name)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Schannel needs a key it can reopen. Dispose the temporary key with the certificate.
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
    }

    private static RemoteRoute Listen(TcpListener server, ServiceKind kind)
    {
        server.Start();
        var settings = new RemoteProxy(ProxyMode.Socks5, "127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port);
        return RemoteRoute.Read(kind, () => settings);
    }

    private static SocketsHttpHandler Handler(RemoteRoute route, X509Certificate2? certificate)
    {
        var handler = route.Handler();
        // This handler alone can opt in to the test root. Leave hostname validation to the runtime.
        handler.SslOptions.CertificateChainPolicy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            DisableCertificateDownloads = true,
            RevocationMode = X509RevocationMode.NoCheck
        };
        if (certificate != null) handler.SslOptions.CertificateChainPolicy.CustomTrustStore.Add(certificate);
        return handler;
    }

    private static async Task<SslStream> Tunnel(TcpClient connection, CancellationToken token)
    {
        var stream = connection.GetStream();
        await Socks5RouteTests.ReadConnect(stream, "service.invalid", 443, token);
        await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, token);
        return new SslStream(stream);
    }

    [Theory]
    [InlineData("service.invalid", true)]
    [InlineData("other.invalid", true)]
    [InlineData("service.invalid", false)]
    public async Task ProxyTunnelPreservesTheHttpsDestinationAndCertificateChecks(string name, bool trusted)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = lifetime.Token;
        using var certificate = Certificate(name);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        var route = Listen(server, ServiceKind.RemoteOcr);
        using var handler = Handler(route, trusted ? certificate : null);
        var probe = ConnectionProbe.Check(new(route.Kind, "https://service.invalid/path/"), route, token, handler);
        using var connection = await server.AcceptTcpClientAsync(token);
        using var tls = await Tunnel(connection, token);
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
        Assert.False(server.Pending());
    }

    [Fact]
    public async Task MicroBinLogsInThroughEachTunnelButOnlyUploadsOnceAfterAnInterruptedCheck()
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = lifetime.Token;
        using var certificate = Certificate("service.invalid");
        using var server = new TcpListener(IPAddress.Loopback, 0);
        var route = Listen(server, ServiceKind.MicroBin);
        var bin = new MicroBin("https://service.invalid/", "admin");
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10];

        foreach (bool retry in new[] { false, true })
        {
            using var handler = Handler(route, certificate);
            var send = bin.Send("synthetic", retry ? null : png, token, handler, route);
            using var connection = await server.AcceptTcpClientAsync(token);
            using var tls = await Tunnel(connection, token);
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
            await tls.WriteAsync("HTTP/1.1 206 Partial Content\r\nContent-Length: 8\r\n\r\n"u8.ToArray(), token);
            await tls.WriteAsync(png, token);
            Assert.Equal(new Uri("https://service.invalid/file/sample"), await send);
        }
        Assert.False(server.Pending());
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
        Assert.StartsWith("Basic ", headers["Authorization"]);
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
