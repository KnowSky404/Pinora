using System;
using Pinora.Core;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class TransferSummary
{
    internal static string Connection(ProxyMode mode, Uri? address = null, bool usesPassword = false)
    {
        if (mode == ProxyMode.Direct) return Ui.Chinese ? "直连" : "Direct connection";
        if (mode == ProxyMode.System) return Ui.Chinese ? "跟随系统，可能按系统或环境规则直连"
            : "System default, may connect directly under system or environment rules";
        string protocol = mode switch
        {
            ProxyMode.Https => "HTTPS",
            ProxyMode.Socks5 => "SOCKS5",
            ProxyMode.Http => "HTTP",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        string endpoint = address == null ? "" : $" · {address.Host}:{address.Port}";
        string auth = usesPassword ? Ui.Chinese ? " · 按需使用已保存的代理密码（Basic）"
            : " · Saved proxy password on request (Basic)" : "";
        return Ui.Chinese ? $"手动 {protocol} 代理{endpoint}{auth}（失败不直连）"
            : $"Manual {protocol} proxy{endpoint}{auth} (no direct fallback)";
    }

    internal static string Route(RemoteRoute? route)
    {
        if (route == null) return "";
        var path = Connection(route.Mode, route.ProxyAddress, route.UsesProxyPassword);
        if (route.Mode == ProxyMode.Direct) return path + "\n";
        return path + (Ui.Chinese ? "\n代理可见目标主机，受信任的 TLS 检查代理可能读取内容。\n"
            : "\nProxies see the destination host. Trusted TLS inspection proxies may read the content.\n");
    }

    internal static string ProbeResult(RemoteDiagnostic result, RemoteRoute route)
    {
        if (result.Outcome is RemoteOutcome.ProxyAuth or RemoteOutcome.Tunnel || result.Status == null)
            return Explain(result, route.Mode);
        string hint = result.Status switch
        {
            401 or 403 => Ui.Chinese ? "匿名请求被拒绝，本次未发送服务凭据。" : "Anonymous request refused. No service credentials were sent.",
            405 or 501 => Ui.Chinese ? "该地址不支持 HEAD，可在工作窗口单独测试模型。" : "HEAD unsupported. Test the model separately in its window.",
            _ => HttpHint(result.Status.Value)
        };
        string scope = Ui.Chinese ? "未验证服务凭据、模型或上传权限。" : "Service credentials, models and upload permissions were not tested.";
        return (Ui.Chinese ? $"收到响应 · HTTP {result.Status}。" : $"Response received · HTTP {result.Status}. ") + hint + " " + scope;
    }

    private static string HttpHint(int code) => code switch
    {
        >= 300 and < 400 => Ui.Chinese ? "未跟随重定向，请核对最终地址。" : "Redirect not followed. Check the final URL.",
        401 or 403 => Ui.Chinese ? "请检查服务凭据和访问权限。" : "Check service credentials and permissions.",
        404 => Ui.Chinese ? "请核对服务地址、路径和模型名称。" : "Check the service URL, path and model name.",
        405 => Ui.Chinese ? "服务不支持该请求方法，请检查接口。" : "Method not allowed. Check the endpoint.",
        407 => Ui.Chinese ? "代理要求认证，请检查代理设置。" : "Proxy authentication required. Check proxy settings.",
        429 => Ui.Chinese ? "请求受限，请检查额度或稍后再试。" : "Rate limited. Check quota or try later.",
        >= 500 => Ui.Chinese ? "服务端异常，请稍后检查服务状态。" : "Server error. Check service status later.",
        >= 400 => Ui.Chinese ? "请求被拒绝，请检查服务配置。" : "Request refused. Check service settings.",
        _ => ""
    };

    internal static string Explain(RemoteDiagnostic result, ProxyMode? mode)
    {
        if (result.Outcome == RemoteOutcome.Tunnel && result.Status is int tunnelCode)
            return Ui.Chinese ? $"代理隧道连接失败（HTTP {tunnelCode}），请检查代理访问规则。"
                : $"Proxy tunnel failed (HTTP {tunnelCode}). Check proxy access rules.";
        if (result.Status == 407 && mode == ProxyMode.Https)
            return Ui.Chinese ? "HTTP 407 · 请核对已保存的代理账户、密码及代理是否支持 Basic 认证。"
                : "HTTP 407 · Check the saved proxy account and password, and that the proxy supports Basic.";
        if (result.Status is int code) return $"HTTP {code} · {HttpHint(code)}";
        return result.Outcome switch
        {
            RemoteOutcome.ProxyPassword => Ui.Chinese
                ? "无法读取代理密码。请到「网络与代理」核对账户并保存代理密码。"
                : "Proxy password unavailable. Check the account and save the password in Network & proxy.",
            RemoteOutcome.Certificate when mode == ProxyMode.Https => Ui.Chinese
                ? "TLS 连接失败，请检查代理和目标服务的证书、主机名与系统时间。"
                : "TLS failed. Check the proxy and service certificates, hostnames and system time.",
            RemoteOutcome.Tunnel when mode == ProxyMode.Socks5 =>
                Ui.Chinese ? "SOCKS5 隧道连接失败。请检查代理端口、目标是否可达及代理是否允许无认证连接。"
                    : "SOCKS5 tunnel failed. Check the port, destination access and whether the proxy allows anonymous connections.",
            RemoteOutcome.Tunnel => Ui.Chinese ? "代理隧道连接失败。请检查端口及代理认证要求（407）。"
                : "Proxy tunnel failed. Check the port and authentication requirements (407).",
            RemoteOutcome.Certificate => Ui.Chinese ? "TLS 连接失败，请检查证书信任和系统时间。" : "TLS failed. Check certificate trust and system time.",
            RemoteOutcome.Dns => Ui.Chinese ? "无法解析主机名，请检查地址和 DNS。" : "Name resolution failed. Check the host and DNS.",
            RemoteOutcome.Connection when mode is { } value && RemoteProxy.IsManual(value) =>
                Ui.Chinese ? "连接失败，请检查代理进程、主机、端口和服务。未改用直连。"
                    : "Connection failed. Check the proxy process, host, port and service. No direct fallback.",
            RemoteOutcome.Connection => Ui.Chinese ? "连接失败，请检查网络及服务地址。" : "Connection failed. Check your network and service URL.",
            RemoteOutcome.Configuration => Ui.Chinese ? "请在远程服务中核对设置并重新保存。" : "Review and save your remote service settings.",
            RemoteOutcome.Cancelled => Ui.Cancelled,
            RemoteOutcome.Timeout => Ui.Chinese ? "连接超时，请检查网络、代理和服务状态。" : "Timed out. Check network, proxy and service status.",
            RemoteOutcome.InvalidResponse => Ui.Chinese ? "响应格式不符合预期，请检查服务接口。" : "Unexpected response. Check the service interface.",
            _ => Ui.OperationFailed
        };
    }

    internal static string? RouteFailure(Exception error, RemoteRoute? route)
    {
        if (error is RouteUnavailableException { Changed: true })
            return Ui.Chinese ? "代理设置已变化，请重新确认。" : "Proxy settings changed. Review the connection again.";
        var result = RemoteDiagnostic.Failure(error);
        return result.Outcome == RemoteOutcome.Failed ? null : Explain(result, route?.Mode);
    }

    internal static string Translation(string text, out bool valid)
    {
        valid = ModelClient.ValidSource(text, out int bytes);
        string count = $"{bytes} / {ModelClient.TranslationByteLimit}";
        if (valid)
            return Ui.Chinese ? $"发送全部文字 · {count} 字节。服务可能保留文字，不发送图片。"
                : $"All text · {count} bytes. The service may retain the text. No image is sent.";
        if (bytes > ModelClient.TranslationByteLimit && !string.IsNullOrWhiteSpace(text))
            return Ui.Chinese ? $"原文超出上限 · {count} 字节（UTF-8）。请缩短原文或分段翻译。"
                : $"Source text too long · {count} bytes (UTF-8). Shorten the text or translate it in parts.";
        return Ui.Chinese ? $"原文为空或只有空白字符 · {count} 字节。请输入要翻译的文字。"
            : $"Source text is empty or contains only whitespace · {count} bytes. Enter text to translate.";
    }

    internal static string ModelFailure(string reason, ModelSubmission? submission)
    {
        if (submission == null) return reason;
        return submission.Stop()
            ? reason + (Ui.Chinese ? " 请求可能已送达，取消无法撤回。请先核对服务记录再重试。"
                : " The service may have received the request. Cancellation cannot recall it. Check before retrying.")
            : reason + (Ui.Chinese ? " 本次请求未提交。" : " This request was not submitted.");
    }

    internal static string UploadFailure(MicroBin? attempt)
    {
        if (attempt?.Receipt != null) return Ui.CheckTheAttachmentAgainWithoutUploading;
        if (attempt?.Submitted == true) return Ui.UploadStatusUnknownCheckTheServer;
        return (Ui.Chinese ? " 图片未提交。" : " Image not submitted.") + Ui.CheckHTTPSURLCredentialsAndPNG;
    }

    internal static string UploadNotice(MicroBin attempt, bool verified)
    {
        if (attempt.Receipt == null)
            return Ui.Chinese ? "未收到有效回执 · 请先检查服务器，避免重复上传" :
                "No valid receipt · Check the server before uploading again";
        if (verified) return Ui.Chinese ? "上传完成 · 已核对附件 PNG 签名" : "Upload complete · Attachment PNG signature verified";
        return Ui.Chinese ? "已收到回执 · 可复查附件，不会重复上传" :
            "Receipt received · Check the attachment without uploading again";
    }

    // Use the same HTTPS validation as the request. Never echo invalid input or private paths.
    internal static string Destination(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return Ui.Chinese ? "填写服务地址后，在发送前确认目标" : "Enter a service address to review the destination";
        try
        {
            var target = new RemoteEndpoint(address.Trim()).Base.GetLeftPart(UriPartial.Authority);
            return Ui.Chinese ? $"目标服务  {target}" : $"Destination  {target}";
        }
        catch (ArgumentException)
        {
            return Ui.Chinese ? "请检查 HTTPS 服务地址" : "Check the HTTPS service address";
        }
    }
}
