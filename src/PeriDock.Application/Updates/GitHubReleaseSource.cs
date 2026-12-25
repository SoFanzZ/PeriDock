using System.Net;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using static PeriDock.Application.Updates.ReleasePaths;

namespace PeriDock.Application.Updates;

public sealed class GitHubReleaseSource(HttpClient client) : IReleaseSource
{
    private const string Feed = "https://api.github.com/repos/SoFanzZ/PeriDock/releases?per_page=100";
    public const string Releases = "https://github.com/SoFanzZ/PeriDock/releases";
    private const int MaxBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };

    // Project only the fields needed to select a release. Older assets can lack a digest.
    private sealed record Release(string TagName, bool Prerelease, bool Draft, Asset[] Assets);
    private sealed record Asset(string Name, long Size, string? Digest = null);

    public string Name => "GitHub";

    public bool IsAssetHost(Uri uri) =>
        uri.IdnHost is "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github.com";

    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken)
    {
        using var api = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        api.CancelAfter(TimeSpan.FromSeconds(6));
        try { return await ReadApiAsync(api.Token).ConfigureAwait(false); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            (error is OperationCanceledException || error is HttpRequestException { StatusCode: null or
                HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or
                HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout }))
        {
            // The public feed remains available when GitHub limits the shared anonymous API quota.
            return await ReadAtomAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<ReleaseInfo>> ReadApiAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Feed);
        request.Headers.UserAgent.ParseAdd("PeriDock");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException();

        // Bound the actual content as well as the declared length, including chunked responses.
        await response.Content.LoadIntoBufferAsync(MaxBytes, cancellationToken).ConfigureAwait(false);
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var entries = await JsonSerializer.DeserializeAsync<Release[]>(stream, Format, cancellationToken)
            .ConfigureAwait(false) ?? throw new JsonException();
        if (entries.Length > 100) throw new JsonException();
        var releases = new List<ReleaseInfo>(entries.Length);
        foreach (var entry in entries)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.TagName) || entry.Assets.Length > 100)
                throw new JsonException();
            var assets = new List<ReleaseAsset>(entry.Assets.Length);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var asset in entry.Assets)
            {
                if (asset == null || string.IsNullOrWhiteSpace(asset.Name) || asset.Size < 0 || !names.Add(asset.Name))
                    throw new JsonException();
                assets.Add(new(asset.Name, asset.Digest, asset.Size));
            }
            releases.Add(new(entry.TagName, entry.Prerelease, entry.Draft) { Assets = assets });
        }
        return releases;
    }

    private async Task<IReadOnlyList<ReleaseInfo>> ReadAtomAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Releases + ".atom");
        request.Headers.UserAgent.ParseAdd("PeriDock");
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException();
        await response.Content.LoadIntoBufferAsync(MaxBytes, token).ConfigureAwait(false);
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes
        });
        XNamespace atom = "http://www.w3.org/2005/Atom";
        var feed = XElement.Load(reader);
        if (feed.Name != atom + "feed") throw new InvalidDataException();
        const string prefix = Releases + "/tag/";
        var entries = new List<ReleaseInfo>();
        foreach (var entry in feed.Elements(atom + "entry"))
        {
            var url = entry.Elements(atom + "link").FirstOrDefault(e => (string?)e.Attribute("rel") == "alternate")
                ?.Attribute("href")?.Value;
            if (url == null || !url.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException();
            var tag = url[prefix.Length..];
            if (ReleaseSelector.IsValidTag(tag))
                entries.Add(new(tag, tag.Split('+', 2)[0].Contains('-'), false));
        }
        return entries;
    }

    // Construct repository links locally. Never navigate to URLs supplied in release metadata.
    public Uri GetPage(string? tag) => new(tag == null ? Releases : $"{Releases}/tag/{Segment(tag)}");
    public Uri GetDownload(string tag, string name) => new($"{Releases}/download/{Segment(tag)}/{Segment(name)}");

}

internal static class ReleasePaths
{
    internal static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (value.Length > 255 || !char.IsAsciiLetterOrDigit(value[0]) ||
            !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+'))
            throw new ArgumentException("Invalid release path segment.", nameof(value));
        return Uri.EscapeDataString(value);
    }
}
