using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Pinora.App.Workflows;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;

namespace Pinora.App.Presentation;

internal sealed record OcrSample(string Code, BitmapSource Image)
{
    internal static OcrSample Create()
    {
        var code = "PINORA " + RandomNumberGenerator.GetInt32(100000, 1000000).ToString(CultureInfo.InvariantCulture);
        return new(code, TextPin.Create(code, 100000).Image);
    }

    internal Task<string> Test(RemoteEndpoint endpoint, string key, string model, CancellationToken token,
        HttpMessageHandler? transport = null, ModelSubmission? submission = null, RemoteRoute? route = null) =>
        ModelClient.Remote(endpoint, key, model, "", "", RemoteEndpoint.Png(Image, token), token, transport, submission, route);

    internal bool Matches(string result) =>
        string.Equals(Code.Replace(" ", ""), result.Trim().Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
}
