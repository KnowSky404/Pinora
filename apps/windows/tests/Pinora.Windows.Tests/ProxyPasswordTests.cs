using System.ComponentModel;
using System.IO;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ProxyPasswordTests
{
    [Fact]
    public void OnlyTheSelectedProxyAndAccountCanReadOrReplaceThePassword()
    {
        var settings = new RemoteProxy(ProxyMode.Https, $"{Guid.NewGuid():N}.invalid", 443, User: "demo");
        var proxy = new ManualProxy(settings);
        var service = new WindowsSecret("RemoteOcr", proxy.Address);
        try
        {
            service.Store("service");
            Assert.Throws<ProxyPasswordException>(() => proxy.Credentials());
            proxy.SavePassword("first");
            var first = proxy.Credentials()!;
            proxy.SavePassword("replacement");
            Assert.Equal("first", first.GetCredential(proxy.Address, "Basic")!.Password);
            var canonical = new ManualProxy(settings with { Host = settings.Host.ToUpperInvariant() });
            var current = canonical.Credentials()!;
            Assert.Equal("replacement", current.GetCredential(proxy.Address, "Basic")!.Password);
            Assert.Null(current.GetCredential(proxy.Address, "Negotiate"));
            Assert.Null(current.GetCredential(new Uri($"http://{settings.Host}:443"), "Basic"));
            Assert.Null(current.GetCredential(new Uri($"https://{settings.Host}:444"), "Basic"));
            foreach (var other in new[] { settings with { User = "Demo" }, settings with { Port = 444 },
                settings with { Host = "other." + settings.Host } })
                Assert.Throws<ProxyPasswordException>(() => new ManualProxy(other).Credentials());
            proxy.ForgetPassword();
            Assert.Throws<ProxyPasswordException>(() => proxy.Credentials());
            Assert.Equal("service", service.Read());
        }
        finally
        {
            proxy.ForgetPassword();
            service.Forget();
        }
    }

    [Fact]
    public void UnreadableAndInvalidPasswordsAreRedactedAndNeverDowngraded()
    {
        var proxy = new ManualProxy(new(ProxyMode.Https, "private.invalid", 443, User: "private"));
        Assert.DoesNotContain("private", proxy.ToString());
        foreach (var error in new Exception[] { new Win32Exception(1168), new IOException("private"),
                     new InvalidDataException("private"), new UnauthorizedAccessException("private") })
        {
            var failure = Assert.Throws<ProxyPasswordException>(() => proxy.Credentials(_ => throw error));
            Assert.Null(failure.InnerException);
            Assert.DoesNotContain("private", failure.Message);
        }
        foreach (var password in new[] { "", "x\r\ny", "\ud800", new string('a', 2561), new string('密', 854) })
            Assert.Throws<ProxyPasswordException>(() => proxy.Credentials(_ => password));
        ManualProxy.ValidatePassword(new string('a', 2560));
    }

    [Fact]
    public void AnonymousProxiesCannotReadWriteOrDeleteCredentials()
    {
        foreach (var mode in new[] { ProxyMode.Http, ProxyMode.Https, ProxyMode.Socks5 })
        {
            var proxy = new ManualProxy(new(mode, "proxy.invalid", 443));
            Assert.Null(proxy.Credentials(_ => throw new InvalidOperationException()));
            Assert.Throws<InvalidOperationException>(() => proxy.SavePassword("synthetic"));
            Assert.Throws<InvalidOperationException>(() => proxy.ForgetPassword());
        }
    }
}
