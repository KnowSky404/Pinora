using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pinora.App.Workflows;

internal static partial class ReleaseCheck
{
    internal const string Page = "https://github.com/KnowSky404/Pinora/releases";
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null
    }) { MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    [GeneratedRegex(@"^([0-9]+\.[0-9]+\.[0-9]+)(?:-(?:native|pre)\.([0-9]+))?$")]
    private static partial Regex VersionPattern();

    private static (Version Number, int Channel, int Iteration)? Parse(string value)
    {
        var match = VersionPattern().Match(value.Split('+', 2)[0]);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var number))
            return null;
        if (!match.Groups[2].Success) return (number, 1, 0);
        return int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int iteration)
            ? (number, 0, iteration) : null;
    }

    internal static Task<string?> Check(string runningVersion, CancellationToken cancellation) =>
        Check(Client, runningVersion, cancellation);

    internal static async Task<string?> Check(HttpClient client, string runningVersion, CancellationToken cancellation)
    {
        var running = Parse(runningVersion) ?? throw new InvalidOperationException("Unknown Pinora version.");
        var best = running;
        string? available = null;
        for (int page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/KnowSky404/Pinora/releases?per_page=100&page={page}");
            request.Headers.UserAgent.ParseAdd("Pinora");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false));
            foreach (var release in document.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean()) continue;
                string? tag = release.GetProperty("tag_name").GetString();
                if (tag == null || !tag.StartsWith("windows-v", StringComparison.Ordinal)) continue;
                string version = tag["windows-v".Length..];
                var candidate = Parse(version);
                if (candidate is not { } next) continue;
                if (next.Channel == 0 && running.Channel == 1 ||
                    next.Channel == 1 && release.GetProperty("prerelease").GetBoolean() ||
                    next.CompareTo(best) <= 0) continue;
                best = next;
                available = version;
            }
            if (document.RootElement.GetArrayLength() < 100) return available;
        }
    }
}
