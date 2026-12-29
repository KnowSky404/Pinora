using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows.Media.Imaging;
using Pinora.Core;

namespace Pinora.App.Workflows;

internal sealed class RemoteEndpoint
{
    public Uri Base { get; }
    public Uri Chat => new(Base, "chat/completions");

    public RemoteEndpoint(string value) => Base = ParseBase(value) ?? throw new ArgumentException();

    internal static Uri? ParseBase(string value)
    {
        if (value.Length is 0 or > 768 ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~:/[]".Contains(c)) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.IsLoopback || uri.Port == 0 || uri.HostNameType is UriHostNameType.Basic or UriHostNameType.Unknown ||
            !uri.IsWellFormedOriginalString() || value.Split('/').Any(s => s is "." or "..") ||
            uri.AbsolutePath.TrimEnd('/').EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return null;
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    internal static HttpClient Client(ServiceKind kind, RemoteRoute? route, HttpMessageHandler? transport)
    {
        if (kind == ServiceKind.LocalTranslation) route = RemoteRoute.Read(kind);
        if (route != null && route.Kind != kind) throw new RouteUnavailableException();
        // Only an injected test transport may run without an explicitly reviewed route.
        var handler = transport ?? route?.Handler() ?? throw new RouteUnavailableException();
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static byte[] Png(BitmapSource source, CancellationToken token = default)
    {
        if (!Recognition.Fits(source.PixelWidth, source.PixelHeight)) throw new ArgumentException();
        using var stream = CaptureOutput.EncodeClipboardPng(source, token);
        if (stream.Length > 16 * 1024 * 1024) throw new ArgumentException();
        return stream.ToArray();
    }
}
