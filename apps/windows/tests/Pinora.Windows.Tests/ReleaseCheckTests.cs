using System.Net;
using System.Net.Http;
using Pinora.App.Workflows;
using Pinora.Core;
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

    [Theory]
    [InlineData("0.9.0", UpdateChannel.Installed, "0.9.1", false)]
    [InlineData("0.9.0", UpdateChannel.Alpha, "0.9.1", false)]
    [InlineData("0.9.0-rc.1+commit", UpdateChannel.Installed, "0.10.0-rc.2", false)]
    [InlineData("0.9.0-rc.1", UpdateChannel.Stable, "0.9.1", false)]
    [InlineData("0.9.0-rc.1", UpdateChannel.Beta, "0.9.1", false)]
    [InlineData("0.9.0-beta.4", UpdateChannel.Installed, "0.11.0-beta.1", true)]
    [InlineData("0.10.0-beta.4", UpdateChannel.Installed, "0.11.0-beta.1", false)]
    [InlineData("0.10.0-beta.4", UpdateChannel.Rc, "0.10.0-rc.2", true)]
    [InlineData("0.10.0-alpha.1", UpdateChannel.Installed, "0.12.0-alpha.1", false)]
    [InlineData("0.10.0-alpha.1", UpdateChannel.Beta, "0.11.0-beta.1", false)]
    [InlineData("0.10.0-alpha.1", UpdateChannel.Stable, null, false)]
    [InlineData("0.8.0-pre.13", UpdateChannel.Installed, "0.9.1", false)]
    public async Task InstalledStageLimitsOffersEvenAcrossHigherCoreVersions(string running, UpdateChannel preference,
        string? expected, bool separateInstall)
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-preview-v0.12.0-alpha.1","draft":false,"prerelease":true},
             {"tag_name":"windows-preview-v0.11.0-beta.1","draft":false,"prerelease":true},
             {"tag_name":"windows-v0.10.0-rc.2","draft":false,"prerelease":true},
             {"tag_name":"windows-v0.9.1","draft":false,"prerelease":false}]
            """));
        var match = await ReleaseCheck.Check(client, running, default, preference);
        Assert.Equal(expected, match?.Version);
        Assert.Equal(separateInstall, match?.SeparateInstall ?? false);
        if (expected == "0.11.0-beta.1")
            Assert.Equal($"{ReleaseCheck.Page}/tag/windows-preview-v{expected}", match!.Address);
    }

    [Theory]
    [InlineData("0.9.0-rc.1")]
    [InlineData("0.10.0-alpha.1")]
    [InlineData("0.10.0-beta.1")]
    public async Task RejectsMismatchedNamespacesAndLegacyPreviewsOnModernChannels(string running)
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-preview-v2.0.0","draft":false,"prerelease":false},
             {"tag_name":"windows-preview-v2.0.0-rc.1","draft":false,"prerelease":true},
             {"tag_name":"windows-v2.0.0-alpha.1","draft":false,"prerelease":true},
             {"tag_name":"windows-v2.0.0-beta.1","draft":false,"prerelease":true},
             {"tag_name":"windows-v2.0.0-pre.1","draft":false,"prerelease":true},
             {"tag_name":"windows-v2.0.0-native.1","draft":false,"prerelease":true},
             {"tag_name":"windows-preview-v2.0.0-beta.2","draft":true,"prerelease":true},
             {"tag_name":"windows-preview-v2.0.0-beta.3","draft":false,"prerelease":false},
             {"tag_name":"windows-preview-v2.0.0-beta.4+build","draft":false,"prerelease":true}]
            """));
        Assert.Null(await ReleaseCheck.Check(client, running, default));
    }

    [Fact]
    public async Task PreviewToStableExplainsSeparateInstallation()
    {
        using HttpClient client = new(new Transport("""
            [{"tag_name":"windows-v0.10.0","draft":false,"prerelease":false}]
            """));
        var match = await ReleaseCheck.Check(client, "0.10.0-beta.1", default);
        Assert.NotNull(match);
        Assert.True(match.SeparateInstall);
    }

    [Fact]
    public async Task HttpFailureRemainsAnError()
    {
        using HttpClient client = new(new Transport("{}", HttpStatusCode.Forbidden));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReleaseCheck.Check(client, "0.8.0", CancellationToken.None));
    }
}
