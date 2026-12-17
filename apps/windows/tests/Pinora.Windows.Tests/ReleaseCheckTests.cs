using System.Net;
using System.Net.Http;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ReleaseCheckTests
{
    private sealed class Transport(string response, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https://api.github.com/repos/KnowSky404/Pinora/releases?per_page=100&page=1", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(response) });
        }
    }

    [Theory]
    [InlineData("0.8.0-native.9", "0.8.0-pre.12")]
    [InlineData("0.8.0-pre.12+build", null)]
    [InlineData("0.8.0", null)]
    public async Task OrdersOfficialWindowsReleasesByVersionAndChannel(string running, string? expected)
    {
        using HttpClient client = new(new Transport("""
            [
                {"tag_name":"windows-v0.8.0-pre.12","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.8.0-pre.9","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.8.0-native.10","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.9.0","draft":true,"prerelease":false},
                {"tag_name":"v99.0.0","draft":false,"prerelease":false}
            ]
            """));
        Assert.Equal(expected, await ReleaseCheck.Check(client, running, CancellationToken.None));
    }

    [Fact]
    public async Task StableWinsOverSameVersionPreview()
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-v0.8.0","draft":false,"prerelease":false},
             {"tag_name":"windows-v0.8.0-pre.100","draft":false,"prerelease":true}]
            """));
        Assert.Equal("0.8.0", await ReleaseCheck.Check(client, "0.8.0-pre.11", CancellationToken.None));
    }

    [Fact]
    public async Task HttpFailureRemainsAnError()
    {
        using HttpClient client = new(new Transport("{}", HttpStatusCode.Forbidden));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReleaseCheck.Check(client, "0.8.0", CancellationToken.None));
    }
}
