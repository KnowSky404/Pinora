using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Pinora.Windows.Tests;

internal static class ProxyTls
{
    internal static X509Certificate2 Certificate(string name)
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

    internal static void Trust(SocketsHttpHandler handler, params X509Certificate2?[] certificates)
    {
        // This handler alone can opt in to the test root. Leave hostname validation to the runtime.
        handler.SslOptions.CertificateChainPolicy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            DisableCertificateDownloads = true,
            RevocationMode = X509RevocationMode.NoCheck
        };
        foreach (var certificate in certificates)
            if (certificate != null) handler.SslOptions.CertificateChainPolicy.CustomTrustStore.Add(certificate);
    }
}
