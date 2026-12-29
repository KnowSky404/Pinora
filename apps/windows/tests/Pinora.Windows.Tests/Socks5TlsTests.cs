using System.IO;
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
    [Theory]
    [InlineData("service.invalid", true)]
    [InlineData("other.invalid", true)]
    [InlineData("service.invalid", false)]
    public async Task ProxyTunnelPreservesTheHttpsDestinationAndCertificateChecks(string name, bool trusted)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = lifetime.Token;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Schannel needs a key it can reopen. Dispose the temporary key with the certificate.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);

        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var settings = new RemoteProxy(ProxyMode.Socks5, "127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port);
        var route = RemoteRoute.Read(ServiceKind.RemoteOcr, () => settings);
        using var handler = route.Handler();
        // This handler alone can opt in to the test root. Leave hostname validation to the runtime.
        handler.SslOptions.CertificateChainPolicy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            DisableCertificateDownloads = true,
            RevocationMode = X509RevocationMode.NoCheck
        };
        if (trusted) handler.SslOptions.CertificateChainPolicy.CustomTrustStore.Add(certificate);
        var probe = ConnectionProbe.Check(new(route.Kind, "https://service.invalid/path/"), route, token, handler);
        using var connection = await server.AcceptTcpClientAsync(token);
        var stream = connection.GetStream();
        await Socks5RouteTests.ReadConnect(stream, "service.invalid", 443, token);
        await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, token);

        using var tls = new SslStream(stream);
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
}
