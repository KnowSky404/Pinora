using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Pinora.App.Workflows;

internal static class ConnectionProbe
{
    // This is also the destination shown for consent. No chat, login or upload operation.
    internal static Uri Target(ServiceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.Address)) throw new ArgumentException();
        return profile.Kind switch
        {
            ServiceKind.RemoteOcr or ServiceKind.RemoteTranslation => new RemoteEndpoint(profile.Address).Base,
            ServiceKind.MicroBin => new MicroBin(profile.Address, "").Base,
            _ => throw new ArgumentException()
        };
    }

    internal static Task<HttpStatusCode> Check(ServiceProfile profile, RemoteRoute route, CancellationToken token,
        HttpMessageHandler? transport = null) => Check(profile, route, token, transport, TimeSpan.FromSeconds(15));

    internal static Task<HttpStatusCode> Check(ServiceProfile profile, RemoteRoute route, CancellationToken token,
        HttpMessageHandler? transport, TimeSpan timeout) => RequestDeadline.Run(async lifetime =>
    {
        var target = Target(profile);
        ArgumentNullException.ThrowIfNull(route);
        using var client = RemoteEndpoint.Client(profile.Kind, route, transport);
        using var request = new HttpRequestMessage(HttpMethod.Head, target);
        lifetime.ThrowIfCancellationRequested();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, lifetime)
                .ConfigureAwait(false);
            // Any HTTP response describes reachability only. Never follow Location or retry with GET.
            return response.StatusCode;
        }
        catch (OperationCanceledException error) when (!lifetime.IsCancellationRequested && error.InnerException is TimeoutException)
        {
            throw new TimeoutException();
        }
    }, token, timeout);
}
