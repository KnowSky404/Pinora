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
    internal ServiceKind Kind { get; }
    internal ProxyMode Mode { get; }
    internal Uri? ProxyAddress { get; }

    private RemoteRoute(ServiceKind kind, ProxyMode mode, Uri? address = null) =>
        (Kind, Mode, ProxyAddress) = (kind, mode, address);

    internal static RemoteRoute Read(ServiceKind kind, Func<RemoteProxy>? read = null)
    {
        if (kind == ServiceKind.LocalTranslation) return new(kind, ProxyMode.Direct);
        try
        {
            var settings = read == null ? RemoteProxyStore.Read() : read();
            var mode = settings.Resolve(kind switch
            {
                ServiceKind.RemoteOcr => settings.Ocr,
                ServiceKind.RemoteTranslation => settings.Translation,
                ServiceKind.MicroBin => settings.Upload,
                _ => throw new ArgumentException()
            });
            return new(kind, mode, Address(settings, mode));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or UriFormatException)
        {
            throw new RouteUnavailableException();
        }
    }

    private static Uri? Address(RemoteProxy settings, ProxyMode mode) => RemoteProxy.IsManual(mode)
        ? new UriBuilder(mode == ProxyMode.Socks5 ? "socks5" : Uri.UriSchemeHttp, settings.Host, settings.Port).Uri
        : null;

    internal void VerifyConsent(Func<RemoteProxy>? read = null)
    {
        var latest = Read(Kind, read);
        if (latest.Mode != Mode || latest.ProxyAddress != ProxyAddress) throw new RouteUnavailableException(true);
    }

    // No implicit local bypass, proxy credentials or alternate destinations for a manual route.
    private sealed class FixedProxy(Uri address) : IWebProxy
    {
        public Uri GetProxy(Uri destination) => address;
        public bool IsBypassed(Uri host) => false;
        public ICredentials? Credentials { get => null; set => throw new NotSupportedException(); }
    }

    internal SocketsHttpHandler Handler() => Handler(Mode, ProxyAddress);

    internal static SocketsHttpHandler UpdateHandler(RemoteProxy settings)
    {
        try
        {
            var mode = settings.Resolve(settings.Updates);
            return Handler(mode, Address(settings, mode));
        }
        catch (Exception error) when (error is ArgumentException or UriFormatException)
        {
            throw new RouteUnavailableException();
        }
    }

    private static SocketsHttpHandler Handler(ProxyMode mode, Uri? address) => new()
    {
        UseProxy = mode != ProxyMode.Direct,
        Proxy = RemoteProxy.IsManual(mode) ? new FixedProxy(address ?? throw new RouteUnavailableException()) : null,
        AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null,
        ConnectTimeout = TimeSpan.FromSeconds(8), MaxResponseHeadersLength = 32
    };
}
