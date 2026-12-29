using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

// One confirmed upload. Only a validated, same-service receipt can be checked again.
internal sealed class MicroBin
{
    public Uri Base { get; }
    public Uri UploadUri => new(Base, "upload");
    public string User { get; }
    public WindowsSecret Credential => new("MicroBin/" + User, UploadUri);
    public Uri? Receipt { get; private set; }
    private int submitted;
    public bool Submitted => Volatile.Read(ref submitted) != 0;
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public MicroBin(string address, string user)
    {
        var endpoint = new RemoteEndpoint(address);
        Base = endpoint.Base.AbsolutePath.EndsWith("/upload/", StringComparison.Ordinal)
            ? new Uri(endpoint.Base, "../") : endpoint.Base;
        if (user.Contains(':') || user.Any(char.IsControl) || Encoding.UTF8.GetByteCount(user) > 256)
            throw new ArgumentException();
        User = user;
    }

    public void Validate(string password)
    {
        if ((User.Length > 0 && password.Length == 0) || password.Any(char.IsControl) ||
            Encoding.UTF8.GetByteCount(password) > 2048) throw new ArgumentException();
    }

    internal Uri FileUri(string location)
    {
        if (location.Length is 0 or > 1024 ||
            location.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~:/[]".Contains(c)) ||
            location.StartsWith("//", StringComparison.Ordinal) || location.Split('/').Any(s => s is "." or "..") ||
            !Uri.TryCreate(Base, location, out var page) || page.Authority != Base.Authority ||
            page.Scheme != Uri.UriSchemeHttps || page.UserInfo.Length != 0)
            throw new InvalidDataException();
        string prefix = Base.AbsolutePath + "upload/";
        if (!page.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException();
        var id = page.AbsolutePath[prefix.Length..];
        if (id.Length is < 1 or > 128 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new InvalidDataException();
        return new Uri(Base, "file/" + id);
    }

    public async Task<Uri> Send(string password, byte[]? png, CancellationToken token,
        HttpMessageHandler? transport = null, RemoteRoute? route = null)
    {
        token.ThrowIfCancellationRequested();
        Validate(password);
        if (png == null ? Receipt == null :
            (Submitted || png.Length > 16 * 1024 * 1024 || !png.AsSpan().StartsWith(Signature)))
            throw new ArgumentException();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        var lifetime = deadline.Token;
        using var client = RemoteEndpoint.Client(ServiceKind.MicroBin, route, transport);
        if (User.Length > 0)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(User + ":" + password)));
            string session = await Login(client, password, lifetime).ConfigureAwait(false);
            client.DefaultRequestHeaders.Add("Cookie", session);
        }
        if (png != null)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("unlisted"), "privacy");
            form.Add(new StringContent("1week"), "expiration");
            form.Add(new StringContent("0"), "burn_after");
            if (User.Length == 0 && password.Length > 0)
                form.Add(new StringContent(password), "uploader_password");
            var file = new ByteArrayContent(png);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "file", "Pinora.png");
            using var upload = new HttpRequestMessage(HttpMethod.Post, UploadUri) { Content = form };
            lifetime.ThrowIfCancellationRequested();
            if (Interlocked.Exchange(ref submitted, 1) != 0) throw new InvalidOperationException();
            using var response = await client.SendAsync(upload, HttpCompletionOption.ResponseHeadersRead, lifetime)
                .ConfigureAwait(false);
            if ((int)response.StatusCode >= 400)
                throw new HttpRequestException("Upload failed.", null, response.StatusCode);
            if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.SeeOther) ||
                !response.Headers.NonValidated.TryGetValues("Location", out var values) || values.Count != 1)
                throw new InvalidDataException();
            Receipt = FileUri(values.Single());
        }
        lifetime.ThrowIfCancellationRequested();
        var uri = Receipt ?? throw new InvalidDataException();
        using var download = new HttpRequestMessage(HttpMethod.Get, uri);
        download.Headers.Range = new RangeHeaderValue(0, Signature.Length - 1);
        using var check = await client.SendAsync(download, HttpCompletionOption.ResponseHeadersRead, lifetime)
            .ConfigureAwait(false);
        if (!check.IsSuccessStatusCode)
            throw new HttpRequestException("Attachment check failed.", null, check.StatusCode);
        if (!CoversPrefix(check)) throw new InvalidDataException();
        using var stream = await check.Content.ReadAsStreamAsync(lifetime).ConfigureAwait(false);
        var header = new byte[Signature.Length];
        await stream.ReadExactlyAsync(header, lifetime).ConfigureAwait(false);
        lifetime.ThrowIfCancellationRequested();
        if (!header.AsSpan().SequenceEqual(Signature)) throw new InvalidDataException();
        return uri;
    }

    private static bool CoversPrefix(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent)) return false;
        if (!response.Content.Headers.NonValidated.TryGetValues("Content-Range", out var values))
            return response.StatusCode == HttpStatusCode.OK;
        return values.Count == 1 && ContentRangeHeaderValue.TryParse(values.Single(), out var range)
            && range.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase)
            && range.From == 0 && range.To >= Signature.Length - 1;
    }

    private async Task<string> Login(HttpClient client, string password, CancellationToken token)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(User), "username");
        form.Add(new StringContent(password), "password");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Base, "admin/")) { Content = form };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException("Login failed.", null, response.StatusCode);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            const string prefix = "microbin_admin_session=";
            foreach (var cookie in cookies)
            {
                var pair = cookie.Split(';', 2)[0];
                if (!pair.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var value = pair[prefix.Length..];
                if (value.Length is > 0 and <= 4096 && value.All(c => c is >= '!' and <= '~' and not ('"' or ',' or '\\')))
                    return pair;
            }
        }
        throw new InvalidDataException();
    }
}
