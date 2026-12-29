using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text.Json;

namespace Pinora.App.Workflows;

internal enum RemoteStage { Probe, Translation, TranslationSample, Ocr, OcrSample, Upload, Attachment }
internal enum RemoteOutcome { Completed, Response, HttpError, ProxyAuth, ProxyPassword, Tunnel, Certificate, Dns, Connection,
    Timeout, Cancelled, InvalidResponse, Configuration, Failed }

// No user strings, request objects or exceptions cross the log boundary.
internal readonly record struct RemoteDiagnostic(RemoteOutcome Outcome, int? Status = null)
{
    internal static RemoteDiagnostic Response(HttpStatusCode code)
    {
        int status = (int)code;
        return status switch
        {
            407 => new(RemoteOutcome.ProxyAuth, status),
            >= 200 and < 300 => new(RemoteOutcome.Response, status),
            >= 300 and <= 599 => new(RemoteOutcome.HttpError, status),
            _ => new(RemoteOutcome.InvalidResponse)
        };
    }

    internal static RemoteDiagnostic Failure(Exception error, bool cancelled = false)
    {
        if (cancelled) return new(RemoteOutcome.Cancelled);
        return error switch
        {
            ProxyPasswordException => new(RemoteOutcome.ProxyPassword),
            RouteUnavailableException => new(RemoteOutcome.Configuration),
            TimeoutException or OperationCanceledException => new(RemoteOutcome.Timeout),
            HttpRequestException { StatusCode: HttpStatusCode.ProxyAuthenticationRequired } => new(RemoteOutcome.ProxyAuth, 407),
            HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError } tunnel =>
                new(RemoteOutcome.Tunnel, (int?)tunnel.StatusCode),
            HttpRequestException { StatusCode: { } code } when (int)code >= 300 => Response(code),
            HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } or
                AuthenticationException => new(RemoteOutcome.Certificate),
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => new(RemoteOutcome.Dns),
            HttpRequestException => new(RemoteOutcome.Connection),
            InvalidDataException or JsonException or EndOfStreamException => new(RemoteOutcome.InvalidResponse),
            _ => new(RemoteOutcome.Failed)
        };
    }

    internal string Summary(RemoteStage stage, TimeSpan duration)
    {
        string bucket = duration.TotalSeconds switch { < 1 => "lt1s", < 5 => "1-5s", < 15 => "5-15s", _ => "ge15s" };
        string status = Status is >= 200 and <= 599 ? FormattableString.Invariant($" http={Status}") : "";
        return $"Remote stage={stage} outcome={Outcome} duration={bucket}{status}";
    }
}
