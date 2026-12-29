using System.IO;
using System.Net;
using System.Net.Http;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class MicroBinTests
{
    private const string Site = "https://example.invalid/sub/";
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    private sealed class Fake(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            send(request);
    }

    private static HttpResponseMessage Redirect(string path = "/sub/upload/A_b-12")
    {
        var response = new HttpResponseMessage(HttpStatusCode.SeeOther);
        response.Headers.TryAddWithoutValidation("Location", path);
        return response;
    }

    private static HttpResponseMessage Attachment(HttpStatusCode status, params string[] ranges)
    {
        var content = new ByteArrayContent(Signature);
        foreach (var range in ranges)
            Assert.True(content.Headers.TryAddWithoutValidation("Content-Range", range));
        return new HttpResponseMessage(status) { Content = content };
    }

    [Fact]
    public Task PreviewRequiresConfirmationAndClearsSecretsWhenIdentityChanges() => StaThread.Run(() =>
    {
        var image = new Whiteboard(200, 100, false).Create();
        var window = new UploadWindow(image);
        try
        {
            window.Show();
            Assert.Same(image, window.Picture.Source);
            Assert.False(window.Copy.IsEnabled);
            Assert.False(window.AutoCopy.IsChecked);
            window.Saved.IsChecked = true;
            window.Address.Text = Site;
            Assert.False(window.Saved.IsChecked);
            window.Secret.Password = "synthetic";
            window.User.Text = "admin";
            Assert.Empty(window.Secret.Password);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ClosingUploadDiscardsTheDisplayedReceiptAndDisablesCopy() => StaThread.Run(() =>
    {
        var window = new UploadWindow(new Whiteboard(64, 48, false).Create());
        try
        {
            window.Show();
            window.Secret.Password = "synthetic";
            window.Link.Text = Site + "file/synthetic";
            window.Copy.IsEnabled = window.Markdown.IsEnabled = true;
        }
        finally { window.Close(); }

        Assert.Empty(window.Secret.Password);
        Assert.Empty(window.Link.Text);
        Assert.False(window.Link.CanUndo);
        Assert.False(window.Copy.IsEnabled);
        Assert.False(window.Markdown.IsEnabled);
    });

    [Theory]
    [InlineData("", "")]
    [InlineData("", "test-password")]
    [InlineData("admin", "test-password")]
    public async Task SendsOneUnlistedPngAndChecksSignature(string user, string password)
    {
        var host = new MicroBin(Site + "upload", user);
        int logins = 0, uploads = 0, verifies = 0;
        var stub = new Fake(async req =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            Assert.Equal(user.Length > 0, req.Headers.Authorization?.Scheme == "Basic");
            if (url == Site + "admin/")
            {
                logins++;
                Assert.False(req.Headers.Contains("Cookie"));
                var login = new HttpResponseMessage();
                login.Headers.TryAddWithoutValidation("Set-Cookie", new[] { "other=ignored", "microbin_admin_session=fake; Secure" });
                return login;
            }
            if (user.Length != 0) Assert.Equal("microbin_admin_session=fake", Assert.Single(req.Headers.GetValues("Cookie")));
            else Assert.False(req.Headers.Contains("Cookie"));
            if (url == Site + "upload")
            {
                uploads++;
                Assert.Equal(HttpMethod.Post, req.Method);
                var form = Assert.IsType<MultipartFormDataContent>(req.Content);
                var parts = form.ToDictionary(p => p.Headers.ContentDisposition!.Name!.Trim('"'));
                Assert.Equal("unlisted", await parts["privacy"].ReadAsStringAsync());
                Assert.Equal("1week", await parts["expiration"].ReadAsStringAsync());
                Assert.Equal("0", await parts["burn_after"].ReadAsStringAsync());
                Assert.Equal("image/png", parts["file"].Headers.ContentType!.MediaType);
                Assert.Equal(Signature, await parts["file"].ReadAsByteArrayAsync());
                Assert.Equal(user.Length == 0 && password.Length > 0, parts.ContainsKey("uploader_password"));
                return Redirect();
            }
            verifies++;
            Assert.Equal(Site + "file/A_b-12", url);
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Equal("bytes=0-7", req.Headers.Range!.ToString());
            return Attachment(HttpStatusCode.PartialContent, "bytes 0-7/42");
        });
        var receipt = await host.Send(password, Signature, default, stub);
        Assert.Equal(Site + "file/A_b-12", receipt.AbsoluteUri);
        Assert.Equal((user.Length == 0 ? 0 : 1, 1, 1), (logins, uploads, verifies));
    }

    [Theory]
    [InlineData(HttpStatusCode.PartialContent, "bytes 8-15/42")]
    [InlineData(HttpStatusCode.PartialContent)]
    [InlineData(HttpStatusCode.PartialContent, "bytes 0-7")]
    [InlineData(HttpStatusCode.PartialContent, "bytes 0-7/42", "bytes 0-7/42")]
    [InlineData(HttpStatusCode.PartialContent, "items 0-7/42")]
    [InlineData(HttpStatusCode.PartialContent, "bytes 0-6/42")]
    [InlineData(HttpStatusCode.PartialContent, "bytes 0-7/7")]
    [InlineData(HttpStatusCode.OK, "bytes 8-15/42")]
    public async Task RejectsUnprovenPngPrefixAndRechecksOnlyTheReceipt(HttpStatusCode status, params string[] ranges)
    {
        var host = new MicroBin(Site, "");
        int uploads = 0, checks = 0;
        Fake Transport() => new(req =>
        {
            if (req.Method == HttpMethod.Post)
            {
                uploads++;
                return Task.FromResult(Redirect());
            }
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Equal(Site + "file/A_b-12", req.RequestUri!.AbsoluteUri);
            Assert.Equal("bytes=0-7", req.Headers.Range!.ToString());
            return Task.FromResult(++checks == 1 ? Attachment(status, ranges)
                : Attachment(HttpStatusCode.PartialContent, "bytes 0-7/*"));
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => host.Send("", Signature, default, Transport()));
        Assert.Equal((1, 1), (uploads, checks));
        Assert.Equal(Site + "file/A_b-12", host.Receipt?.AbsoluteUri);
        Assert.Equal(Ui.CheckTheAttachmentAgainWithoutUploading, TransferSummary.UploadFailure(host));
        Assert.DoesNotContain("A_b-12", TransferSummary.UploadNotice(host, false));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Send("", Signature, default, Transport()));
        Assert.Equal(host.Receipt, await host.Send("", null, default, Transport()));
        Assert.Equal((1, 2), (uploads, checks));
    }

    [Fact]
    public async Task NeverFollowsUntrustedReceiptsOrRetriesAmbiguousUpload()
    {
        foreach (var location in new[] { "//other.invalid/sub/upload/A", "https://example.invalid:8443/sub/upload/A",
            "https://x@example.invalid/sub/upload/A", "/sub/upload/../upload/A", "/sub/incorrect",
            "/upload/A", "/sub/upload/A?token", "/sub/upload/A#b", "/sub/upload/%2f", "/sub/upload/ab/c" })
        {
            var host = new MicroBin(Site, "");
            int calls = 0;
            var stub = new Fake(_ => { calls++; return Task.FromResult(Redirect(location)); });
            await Assert.ThrowsAsync<InvalidDataException>(() => host.Send("", Signature, default, stub));
            Assert.True(host.Submitted);
            Assert.Null(host.Receipt);
            await Assert.ThrowsAsync<ArgumentException>(() => host.Send("", Signature, default, stub));
            Assert.Equal(1, calls);
        }
    }

    [Fact]
    public async Task DisconnectBeforeAReceiptLeavesOneUnrepeatableSubmission()
    {
        var host = new MicroBin(Site, "");
        int calls = 0;
        var transport = new Fake(_ => { calls++; throw new HttpRequestException("private"); });
        Assert.Contains(Ui.Chinese ? "图片未提交" : "Image not submitted", TransferSummary.UploadFailure(host));
        await Assert.ThrowsAsync<HttpRequestException>(() => host.Send("", Signature, default, transport));
        Assert.Equal(Ui.UploadStatusUnknownCheckTheServer, TransferSummary.UploadFailure(host));
        Assert.Contains(Ui.Chinese ? "未收到有效回执" : "No valid receipt", TransferSummary.UploadNotice(host, false));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Send("", Signature, default, transport));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Send("", null, default, transport));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task AllowsOnlyVerificationAfterBrokenDownloadAndDiscardsLateResult()
    {
        var host = new MicroBin(Site, "");
        var stub = new Fake(req => Task.FromResult(req.Method == HttpMethod.Post ? Redirect("upload/A_b-12")
            : new HttpResponseMessage { Content = new StringContent("not a png") }));
        await Assert.ThrowsAsync<InvalidDataException>(() => host.Send("", Signature, default, stub));
        Assert.NotNull(host.Receipt);
        Assert.Equal(Ui.CheckTheAttachmentAgainWithoutUploading, TransferSummary.UploadFailure(host));
        Assert.DoesNotContain("A_b-12", TransferSummary.UploadNotice(host, false));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Send("", Signature, default, stub));
        using var cancel = new CancellationTokenSource();
        Fake Verify(bool late) => new(req =>
        {
            Assert.Equal(HttpMethod.Get, req.Method);
            if (late) cancel.Cancel();
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Signature) });
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Send("", null, cancel.Token, Verify(true)));
        Assert.Equal(Site + "file/A_b-12", (await host.Send("", null, default, Verify(false))).AbsoluteUri);
        Assert.Contains("PNG", TransferSummary.UploadNotice(host, true));
    }
}
