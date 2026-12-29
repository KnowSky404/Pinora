using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class TranslationSample
{
    internal const string Text = "The blue notebook is on the desk.";

    internal static string Prompt(string model, string target, bool saved) => Ui.Chinese
        ? $"使用{(saved ? "已保存" : "本次输入")}的密钥测试模型 {model}，将以下样例翻译为{Ui.Choice(target)}？\n\n“{Text}”\n\n不会发送输入框中的原文或图片。服务可能计费。"
        : $"Test {model} with the {(saved ? "saved" : "entered")} key by translating this sample into {target}?\n\n“{Text}”\n\nYour input and images stay local. Charges may apply.";

    // ModelClient checks the response structure, finish reason and non-empty text.
    // No source or bitmap parameter, and no model-generated text returned to the work window.
    internal static async Task Test(RemoteEndpoint endpoint, string key, string model, string target,
        CancellationToken token, HttpMessageHandler? transport = null, ModelSubmission? submission = null,
        RemoteRoute? route = null)
    {
        _ = await ModelClient.Remote(endpoint, key, model, Text, target, null, token, transport, submission, route)
            .ConfigureAwait(false);
    }
}
