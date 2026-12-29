using System;
using System.Net;
using System.Net.Http;
using System.Text;
using Pinora.Core;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class TransferSummary
{
    internal static string Route(RemoteRoute? route)
    {
        if (route == null) return "";
        if (route.Mode == ProxyMode.Direct) return Ui.Chinese ? "直连\n" : "Direct connection\n";
        string path;
        if (route.ProxyAddress is { } proxy)
            path = Ui.Chinese ? $"手动 HTTP 代理 · {proxy.Host}:{proxy.Port}（失败不直连）"
                : $"Manual HTTP proxy · {proxy.Host}:{proxy.Port} (no direct fallback)";
        else
            path = Ui.Chinese ? "系统代理 · 可能按系统或环境规则直连"
                : "System proxy · System or environment rules may connect directly";
        return path + (Ui.Chinese ? "\n代理可见目标主机，受信任的 TLS 检查代理可能读取内容。\n"
            : "\nProxies see the destination host. Trusted TLS inspection proxies may read the content.\n");
    }

    internal static string? RouteFailure(Exception error, RemoteRoute? route) => error switch
    {
        RouteUnavailableException { Changed: true } => Ui.Chinese ? "代理设置已变化，请重新确认。"
            : "Proxy settings changed. Review the connection again.",
        RouteUnavailableException => Ui.Chinese ? "无法读取代理设置，请在远程服务中检查并重新保存。"
            : "Check and save your proxy settings again in Services.",
        HttpRequestException { StatusCode: HttpStatusCode.ProxyAuthenticationRequired } =>
            Ui.Chinese ? "代理要求认证（407），请检查代理设置。" : "Proxy authentication required (407). Check proxy settings.",
        HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError, StatusCode: null } =>
            Ui.Chinese ? "代理隧道连接失败。请检查端口和代理是否要求认证（407）。"
                : "Proxy tunnel failed. Check the port and whether authentication is required (407).",
        HttpRequestException when route?.Mode == ProxyMode.Manual =>
            Ui.Chinese ? "连接失败，请检查代理进程、主机、端口和服务。未改用直连。"
                : "Connection failed. Check the proxy process, host, port and service. No direct fallback.",
        _ => null
    };

    internal static string Translation(string text)
    {
        int bytes = Encoding.UTF8.GetByteCount(text);
        return Ui.Chinese ? $"发送全部文字 · {bytes} / 32768 字节。服务可能保留文字，不发送图片。"
            : $"All text · {bytes} / 32768 bytes. The service may retain the text. No image is sent.";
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
