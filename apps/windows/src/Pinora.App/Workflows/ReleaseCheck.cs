using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Pinora.Core;

namespace Pinora.App.Workflows;

internal static class ReleaseCheck
{
    internal const string Page = "https://github.com/KnowSky404/Pinora/releases";
    private const string MainPrefix = "windows-v";
    private const string PreviewPrefix = "windows-preview-v";
    private static readonly Version LastSharedPreview = new(0, 9, 0);

    internal sealed record Match(string Version, string Tag, bool SeparateInstall = false)
    {
        internal string Address => $"{Page}/tag/{Uri.EscapeDataString(Tag)}";
    }

    // Preview became a separate application after the last shared Alpha/Beta release.
    private static bool IsPreview(UpdateChannel stage, Version number) =>
        (stage is UpdateChannel.Alpha or UpdateChannel.Beta) && number > LastSharedPreview;

    internal static Task<Match?> Check(string runningVersion, UpdateChannel preference, CancellationToken cancellation) =>
        Check(runningVersion, preference, RemoteProxyStore.Read(), cancellation);

    internal static async Task<Match?> Check(string runningVersion, UpdateChannel preference, RemoteProxy settings,
        CancellationToken cancellation)
    {
        using var client = new HttpClient(RemoteRoute.UpdateHandler(settings))
        {
            Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
        return await Check(client, runningVersion, cancellation, preference).ConfigureAwait(false);
    }

    internal static async Task<Match?> Check(HttpClient client, string runningVersion, CancellationToken cancellation,
        UpdateChannel preference = UpdateChannel.Installed)
    {
        var running = WindowsReleaseVersion.Parse(runningVersion.Split('+', 2)[0]) ?? throw new InvalidOperationException("Unknown Pinora version.");
        var installed = ReleaseChannels.Stage(running);
        bool installedPreview = IsPreview(installed, running.Number);
        var eligible = ReleaseChannels.Choices(ReleaseChannels.Effective(installed, preference));
        var best = running;
        Match? available = null;
        for (int page = 1; ; page++)
        {
            cancellation.ThrowIfCancellationRequested();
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
                if (tag == null) continue;
                bool preview = tag.StartsWith(PreviewPrefix, StringComparison.Ordinal);
                if (!preview && !tag.StartsWith(MainPrefix, StringComparison.Ordinal)) continue;
                string version = tag[(preview ? PreviewPrefix.Length : MainPrefix.Length)..];
                var candidate = WindowsReleaseVersion.Parse(version);
                if (candidate is not { } next) continue;
                var stage = ReleaseChannels.Stage(next);
                if (preview != IsPreview(stage, next.Number) || !eligible.Contains(stage) ||
                    next.IsStable == release.GetProperty("prerelease").GetBoolean() ||
                    next.CompareTo(best) <= 0) continue;
                best = next;
                available = new Match(version, tag, installedPreview != preview);
            }
            cancellation.ThrowIfCancellationRequested();
            if (document.RootElement.GetArrayLength() < 100) return available;
        }
    }
}
