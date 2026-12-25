using System.Net;
using System.Text.Json;

namespace PeriDock.Application.Updates;

// An operator must first establish the official mirror, publish the same files
// and verify its redirect hosts. User preferences alone cannot activate a URL.
public sealed class ReleaseSources(HttpClient client, bool mirrorAvailable)
{
    private readonly GitHubReleaseSource github = new(client);
    private readonly GiteeReleaseSource gitee = new(client);
    public bool MirrorAvailable { get; } = mirrorAvailable;
    public IReleaseSource Select(bool preferGitee) => preferGitee && MirrorAvailable ? gitee : github;
}

public sealed class GiteeReleaseSource(HttpClient client) : IReleaseSource
{
    private const string Feed = "https://gitee.com/api/v5/repos/SoFanzZ/PeriDock/releases?per_page=100";
    private const string Pages = "https://gitee.com/SoFanzZ/PeriDock/releases";
    private const int MaxBytes = 4 * 1024 * 1024;
    private sealed record Release(string TagName, bool Prerelease, Asset[] Assets, bool Draft = false);
    private sealed record Asset(string Name, long? Size = null);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false, MaxDepth = 32
    };

    public string Name => "Gitee";
    public bool IsAssetHost(Uri uri) => uri.IdnHost == "gitee.com";
    public Uri GetPage(string? tag) => new(tag == null ? Pages : $"{Pages}/tag/{ReleasePaths.Segment(tag)}");
    public Uri GetDownload(string tag, string name) =>
        new($"{Pages}/download/{ReleasePaths.Segment(tag)}/{ReleasePaths.Segment(name)}");

    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Feed);
        request.Headers.UserAgent.ParseAdd("PeriDock");
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException();
        await response.Content.LoadIntoBufferAsync(MaxBytes, cancellationToken).ConfigureAwait(false);
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var entries = await JsonSerializer.DeserializeAsync<Release[]>(stream, Format, cancellationToken)
            .ConfigureAwait(false) ?? throw new JsonException();
        if (entries.Length > 100) throw new JsonException();
        var result = new List<ReleaseInfo>();
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry == null || entry.Assets.Length > 100 || !tags.Add(entry.TagName)) throw new JsonException();
            if (entry.Draft || !ReleaseSelector.IsValidTag(entry.TagName)) continue;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var a in entry.Assets)
                if (a == null || string.IsNullOrWhiteSpace(a.Name) || a.Size < 0 || !names.Add(a.Name))
                    throw new JsonException();
            // Gitee does not always include asset size. Require the exact sidecar
            // pair for each package and always verify it during download.
            var assets = entry.Assets.Where(a => a.Name.StartsWith("PeriDock-", StringComparison.Ordinal) &&
                (a.Name.EndsWith(".sha256", StringComparison.Ordinal) || names.Contains(a.Name + ".sha256")))
                .Select(a => new ReleaseAsset(a.Name, null, a.Size)).ToArray();
            if (!assets.Any(a => !a.Name.EndsWith(".sha256", StringComparison.Ordinal))) continue;
            result.Add(new(entry.TagName, entry.Prerelease, false) { Assets = assets, RequireChecksum = true });
        }
        return result;
    }

    // If the user already checked GitHub in this session, never discard the
    // known origin digest when changing to a mirror of the same release.
    public static ReleaseInfo WithOrigin(ReleaseInfo mirror, ReleaseInfo origin)
    {
        if (mirror.Tag != origin.Tag || mirror.Draft || origin.Draft || mirror.Prerelease != origin.Prerelease)
            throw new InvalidDataException();
        var result = new List<ReleaseAsset>();
        foreach (var asset in mirror.Assets)
        {
            var official = origin.Assets.FirstOrDefault(a => a.Name == asset.Name);
            if (official == null)
            {
                if (origin.Assets.Count != 0) continue;
                result.Add(asset);
                continue;
            }
            if (asset.Size.HasValue && official.Size.HasValue && asset.Size != official.Size ||
                asset.Digest != null && official.Digest != null &&
                !string.Equals(asset.Digest, official.Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            result.Add(official);
        }
        if (result.Count == 0) throw new InvalidDataException();
        return mirror with { Assets = result, RequireChecksum = true };
    }
}
