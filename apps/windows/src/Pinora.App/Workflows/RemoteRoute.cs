using System;
using System.Net;
using System.Net.Http;
using Pinora.Core;

namespace Pinora.App.Workflows;

internal sealed class RouteUnavailableException(bool changed = false) : InvalidOperationException
{
    internal bool Changed { get; } = changed;
}

// A single operation owns this snapshot, including any login and attachment verification.
internal sealed class RemoteRoute
{
    private readonly ManualProxy? proxy;
    internal ServiceKind Kind { get; }
    internal ProxyMode Mode { get; }
    internal Uri? ProxyAddress => proxy?.Address;
    internal bool UsesProxyPassword => proxy?.UsesPassword == true;

    private RemoteRoute(ServiceKind kind, ProxyMode mode, ManualProxy? proxy = null) =>
        (Kind, Mode, this.proxy) = (kind, mode, proxy);

    internal static ProxyMode Resolve(ServiceKind kind, RemoteProxy settings) => settings.Resolve(kind switch
    {
        ServiceKind.RemoteOcr => settings.Ocr,
        ServiceKind.RemoteTranslation => settings.Translation,
        ServiceKind.MicroBin => settings.Upload,
        _ => throw new ArgumentException()
    });

    internal static RemoteRoute Read(ServiceKind kind, Func<RemoteProxy>? read = null)
    {
        if (kind == ServiceKind.LocalTranslation) return new(kind, ProxyMode.Direct);
        try
        {
            var settings = read == null ? RemoteProxyStore.Read() : read();
            var mode = Resolve(kind, settings);
            return new(kind, mode, Manual(settings, mode));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or UriFormatException)
        {
            throw new RouteUnavailableException();
        }
    }

    private static ManualProxy? Manual(RemoteProxy settings, ProxyMode mode) =>
        RemoteProxy.IsManual(mode) ? new ManualProxy(settings) : null;

    internal void VerifyConsent(Func<RemoteProxy>? read = null)
    {
        var latest = Read(Kind, read);
        if (latest.Mode != Mode || latest.proxy != proxy) throw new RouteUnavailableException(true);
    }

    // Only this operation's explicit credentials. No implicit local bypass or alternate destinations.
    private sealed class FixedProxy(Uri address, ICredentials? credentials) : IWebProxy
    {
        public Uri GetProxy(Uri destination) => address;
        public bool IsBypassed(Uri host) => false;
        public ICredentials? Credentials { get => credentials; set => throw new NotSupportedException(); }
    }

    internal SocketsHttpHandler Handler(Func<ManualProxy, string>? read = null) => Handler(Mode, proxy, read);

    internal static SocketsHttpHandler UpdateHandler(RemoteProxy settings, Func<ManualProxy, string>? read = null)
    {
        try
        {
            var mode = settings.Resolve(settings.Updates);
            return Handler(mode, Manual(settings, mode), read);
        }
        catch (Exception error) when (error is ArgumentException or UriFormatException)
        {
            throw new RouteUnavailableException();
        }
    }

    private static SocketsHttpHandler Handler(ProxyMode mode, ManualProxy? proxy, Func<ManualProxy, string>? read)
    {
        FixedProxy? fixedProxy = null;
        if (RemoteProxy.IsManual(mode))
        {
            if (proxy == null) throw new RouteUnavailableException();
            fixedProxy = new FixedProxy(proxy.Address, proxy.Credentials(read));
        }
        return new()
        {
            UseProxy = mode != ProxyMode.Direct, Proxy = fixedProxy,
            AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null,
            ConnectTimeout = TimeSpan.FromSeconds(8), MaxResponseHeadersLength = 32
        };
    }
}
