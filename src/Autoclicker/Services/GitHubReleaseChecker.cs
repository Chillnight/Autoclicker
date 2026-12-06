using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Autoclicker.Services;

internal sealed class GitHubReleaseChecker : IDisposable
{
    private static readonly Uri LatestReleaseEndpoint = new(
        "https://api.github.com/repos/Chillnight/Autoclicker/releases/latest");
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    private const int MaximumResponseBytes = 64 * 1024;
    private static readonly Regex VersionTag = new(
        "\\Av?(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:\\.(0|[1-9][0-9]*))?\\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HttpClient client;
    private readonly bool ownsClient;

    public GitHubReleaseChecker()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseDefaultCredentials = false
        };
        client = new HttpClient(handler, disposeHandler: true) { Timeout = RequestTimeout };
        ownsClient = true;
    }

    internal GitHubReleaseChecker(HttpClient client) => this.client = client;

    public async Task<ReleaseCheckResult> CheckAsync(Version currentVersion, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseEndpoint);
        request.Headers.UserAgent.ParseAdd("Autoclicker/1.0");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                return ReleaseCheckResult.Unavailable("GitHub rate limit reached. Try again later.");
            if (!response.IsSuccessStatusCode)
                return ReleaseCheckResult.Unavailable("Could not check for updates. Try again later.");
            if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
                return ReleaseCheckResult.Unavailable("GitHub returned an oversized release response.");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, timeout.Token);
                if (read == 0) break;
                if (buffer.Length + read > MaximumResponseBytes)
                    return ReleaseCheckResult.Unavailable("GitHub returned an oversized release response.");
                buffer.Write(chunk, 0, read);
            }

            using var json = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)));
            var root = json.RootElement;
            if (!root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False
                || !root.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.False
                || !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
                || !TryParseTag(tag.GetString(), out var latestVersion))
                return ReleaseCheckResult.Unavailable("GitHub returned an invalid stable release.");

            var canonicalUrl = new Uri($"https://github.com/Chillnight/Autoclicker/releases/tag/{Uri.EscapeDataString(tag.GetString()!)}");
            return latestVersion > Normalize(currentVersion)
                ? ReleaseCheckResult.UpdateAvailable(latestVersion, canonicalUrl)
                : ReleaseCheckResult.UpToDate(latestVersion);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ReleaseCheckResult.Unavailable("Update check timed out. Try again later.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or
                                   InvalidOperationException or ArgumentException or OverflowException)
        {
            return ReleaseCheckResult.Unavailable("Could not check for updates. Try again later.");
        }
    }

    internal static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (tag is null || !VersionTag.IsMatch(tag)) return false;
        var normalized = tag[0] is 'v' or 'V' ? tag[1..] : tag;
        if (!Version.TryParse(normalized, out var parsed)) return false;
        version = Normalize(parsed);
        return true;
    }

    internal static Version Normalize(Version version) => new(
        Math.Max(0, version.Major), Math.Max(0, version.Minor), Math.Max(0, version.Build), Math.Max(0, version.Revision));

    public void Dispose()
    {
        if (ownsClient) client.Dispose();
    }
}

internal enum ReleaseCheckState { UpToDate, UpdateAvailable, Unavailable }

internal sealed record ReleaseCheckResult(ReleaseCheckState State, Version? LatestVersion, Uri? ReleaseUrl, string? Message)
{
    public static ReleaseCheckResult UpToDate(Version version) => new(ReleaseCheckState.UpToDate, version, null, null);
    public static ReleaseCheckResult UpdateAvailable(Version version, Uri url) => new(ReleaseCheckState.UpdateAvailable, version, url, null);
    public static ReleaseCheckResult Unavailable(string message) => new(ReleaseCheckState.Unavailable, null, null, message);
}
