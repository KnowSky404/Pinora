using System;
using System.Text;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class TransferSummary
{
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
