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
    [InlineData("0.8.0-native.9", "0.8.0-pre.13")]
    [InlineData("0.8.0-pre.12+build", "0.8.0-pre.13")]
    [InlineData("0.8.0-pre.13+build", null)]
    [InlineData("0.8.0", null)]
    public async Task OrdersOfficialWindowsReleasesByVersionAndChannel(string running, string? expected)
    {
        using HttpClient client = new(new Transport("""
            [
                {"tag_name":"windows-v0.8.0-pre.12","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.8.0-pre.14","draft":true,"prerelease":true},
                {"tag_name":"windows-v0.8.0-pre.13","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.8.0-pre.9","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.8.0-native.10","draft":false,"prerelease":true},
                {"tag_name":"windows-v0.9.0","draft":true,"prerelease":false},
                {"tag_name":"v99.0.0","draft":false,"prerelease":false}
            ]
            """));
        var match = await ReleaseCheck.Check(client, running, CancellationToken.None);
        Assert.Equal(expected, match?.Version);
        Assert.Equal(expected == null ? null : $"https://github.com/KnowSky404/Pinora/releases/tag/windows-v{expected}", match?.Address);
    }

    [Fact]
    public async Task StableWinsOverSameVersionPreview()
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-v0.8.0","draft":false,"prerelease":false},
             {"tag_name":"windows-v0.8.0-pre.100","draft":false,"prerelease":true}]
            """));
        Assert.Equal("0.8.0", (await ReleaseCheck.Check(client, "0.8.0-pre.11", CancellationToken.None))?.Version);
    }

    [Fact]
    public async Task ValidatesTheEntireTagAndIgnoresTheApiSuppliedUrl()
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-v1.3.0+../other", "draft":false,"prerelease":false},
             {"tag_name":"windows-v1.2.0\n", "draft":false,"prerelease":false},
             {"tag_name":"windows-v1.1.0-native.2", "draft":false,"prerelease":true,"html_url":"https://example.org/wrong"}]
            """));
        var match = await ReleaseCheck.Check(client, "1.0.0-pre.1+build", CancellationToken.None);
        Assert.NotNull(match);
        Assert.Equal("windows-v1.1.0-native.2", match.Tag);
        Assert.Equal("https://github.com/KnowSky404/Pinora/releases/tag/windows-v1.1.0-native.2", match.Address);
    }

    [Theory]
    [InlineData("0.9.0", null)]
    [InlineData("0.8.0-alpha.1", "0.9.0-beta.2")]
    [InlineData("0.9.0-beta.2", null)]
    public async Task SelectsOnlyEligibleAndCorrectlyFlaggedReleases(string running, string? expected)
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-v0.9.0-beta.2","draft":false,"prerelease":true},
             {"tag_name":"windows-v0.9.0-beta.1","draft":false,"prerelease":true},
             {"tag_name":"windows-v1.0.0-beta.9","draft":false,"prerelease":false},
             {"tag_name":"windows-v1.0.0","draft":false,"prerelease":true}]
            """));
        Assert.Equal(expected, (await ReleaseCheck.Check(client, running, CancellationToken.None))?.Version);
    }

    [Fact]
    public async Task HttpFailureRemainsAnError()
    {
        using HttpClient client = new(new Transport("{}", HttpStatusCode.Forbidden));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReleaseCheck.Check(client, "0.8.0", CancellationToken.None));
    }
}
