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

    public RemoteEndpoint(string value)
    {
        if (value.Length is 0 or > 768 ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~:/[]".Contains(c)) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.IsLoopback || uri.Port == 0 || uri.HostNameType is UriHostNameType.Basic or UriHostNameType.Unknown ||
            !uri.IsWellFormedOriginalString() || value.Split('/').Any(s => s is "." or "..") ||
            uri.AbsolutePath.TrimEnd('/').EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException();
        Base = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    public static HttpClient Client(HttpMessageHandler? transport) =>
        new(transport ?? new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(8), MaxResponseHeadersLength = 32,
            ActivityHeadersPropagator = null
        }) { Timeout = Timeout.InfiniteTimeSpan };

    public static byte[] Png(BitmapSource source, CancellationToken token = default)
    {
        if (!Recognition.Fits(source.PixelWidth, source.PixelHeight)) throw new ArgumentException();
        using var stream = CaptureOutput.EncodeClipboardPng(source, token);
        if (stream.Length > 16 * 1024 * 1024) throw new ArgumentException();
        return stream.ToArray();
    }
}
