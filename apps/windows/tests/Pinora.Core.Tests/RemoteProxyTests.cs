using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class RemoteProxyTests
{
    [Theory]
    [InlineData("127.0.0.1", 1)]
    [InlineData("localhost", 65535)]
    [InlineData("proxy-2.example.invalid", 8080)]
    [InlineData("[::1]", 80)]
    [InlineData("2001:db8::1", 9876)]
    public void ManualProxyIsAHostAndSeparatePort(string host, int port)
    {
        foreach (var mode in new[] { ProxyMode.Http, ProxyMode.Socks5, ProxyMode.Https })
        {
            var proxy = new RemoteProxy(mode, host, port, ProxyOverride.Direct, ProxyOverride.System);
            Assert.Equal(ProxyMode.Direct, proxy.Resolve(proxy.Ocr));
            Assert.Equal(ProxyMode.System, proxy.Resolve(proxy.Translation));
            Assert.Equal(mode, proxy.Resolve(proxy.Upload));
            Assert.Equal(ProxyMode.System, proxy.Resolve(proxy.Updates));
            Assert.DoesNotContain(host, proxy.ToString());
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("name:pass@host")]
    [InlineData("http://host")]
    [InlineData("host?query")]
    [InlineData("host#fragment")]
    [InlineData("host/path")]
    [InlineData("host:3128")]
    [InlineData("[::1]:8080")]
    [InlineData("proxy\n")]
    [InlineData("proxy host")]
    [InlineData("-proxy")]
    [InlineData("abc..invalid")]
    [InlineData("127.1")]
    [InlineData("0x7f000001")]
    [InlineData("999.100.2.3")]
    [InlineData("0177.0.0.1")]
    [InlineData("fe80::1%1")]
    public void InvalidHostsFailClosed(string? host)
    {
        foreach (var mode in new[] { ProxyMode.Http, ProxyMode.Socks5, ProxyMode.Https })
            Assert.Throws<ArgumentException>(() => new RemoteProxy(mode, host!, 80).Validate());
    }

    [Fact]
    public void OnlyHttpsProxiesCanHaveAnExplicitAccount()
    {
        var proxy = new RemoteProxy(ProxyMode.Https, "proxy.invalid", 443, User: "团队@example.invalid");
        proxy.Validate();
        Assert.DoesNotContain(proxy.User, proxy.ToString());
        foreach (var mode in new[] { ProxyMode.Http, ProxyMode.Socks5 })
            Assert.Throws<ArgumentException>(() => (proxy with { Mode = mode }).Validate());
        foreach (var mode in new[] { ProxyMode.Direct, ProxyMode.System })
            Assert.Throws<ArgumentException>(() => new RemoteProxy(mode, User: proxy.User).Validate());
        foreach (var user in new[] { null, " ", " name", "name ", "one:two", "a\nb", "\ud800", new string('a', 129) })
            Assert.Throws<ArgumentException>(() => (proxy with { User = user! }).Validate());
    }

    [Fact]
    public void InvalidSettingsNeverBecomeDirectOverrides()
    {
        Assert.Equal(ProxyMode.Direct, new RemoteProxy().Resolve(ProxyOverride.Inherit));
        Assert.Equal(ProxyMode.System, new RemoteProxy(ProxyMode.System).Resolve(ProxyOverride.Inherit));
        foreach (var proxy in new RemoteProxy[]
        {
            new((ProxyMode)99), new(Host: "proxy"), new(Port: 80), new(Ocr: (ProxyOverride)99),
            new(Translation: (ProxyOverride)99), new(Upload: (ProxyOverride)99), new(Updates: (ProxyOverride)99),
            new(ProxyMode.Http, "host", 0), new(ProxyMode.Http, "host", 65536),
            new(ProxyMode.Socks5, "host", -1), new(ProxyMode.Socks5, "host", 65536)
        })
            Assert.Throws<ArgumentException>(() => proxy.Resolve(ProxyOverride.Direct));
        Assert.Throws<ArgumentException>(() => new RemoteProxy().Resolve((ProxyOverride)99));
    }
}
