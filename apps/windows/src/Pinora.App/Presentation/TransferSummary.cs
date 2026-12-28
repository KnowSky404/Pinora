using System;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class TransferSummary
{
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
