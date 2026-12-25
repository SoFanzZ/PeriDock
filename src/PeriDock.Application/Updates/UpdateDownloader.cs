using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PeriDock.Application.Updates;

public enum PackageKind { Installer, Portable, FrameworkDependent }

// The supplied client must have automatic redirects disabled. The caller owns the overall timeout.
public sealed class UpdateDownloader(HttpClient client, IReleaseSource source)
{
    private const int MaxPackage = 200 * 1024 * 1024;
    private const int MaxChecksum = 512;

    public async Task<string> DownloadAsync(ReleaseMatch match, PackageKind kind, string directory,
        IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        cancellationToken.ThrowIfCancellationRequested();
        var release = match.Release;
        if (match.Relation != VersionRelation.NewerAvailable || release.Draft || !ReleaseSelector.IsValidTag(release.Tag))
            throw new InvalidDataException();

        var version = release.Tag[0] is 'v' or 'V' ? release.Tag[1..] : release.Tag;
        var suffix = kind switch
        {
            PackageKind.Installer => "setup.exe",
            PackageKind.Portable => "self-contained.zip",
            PackageKind.FrameworkDependent => "desktop-runtime.zip",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var name = $"PeriDock-{version}-win-x64-{suffix}";
        var asset = FindAsset(release, name);
        if (asset == null && release.Assets.Count != 0 || asset?.Size is <= 0 or > MaxPackage)
            throw new InvalidDataException();
        var hash = asset?.Digest is { } digest
            ? ParseDigest(digest)
            : await ReadChecksumAsync(release, name, cancellationToken).ConfigureAwait(false);

        using var response = await GetAsync(source.GetDownload(release.Tag, name), cancellationToken).ConfigureAwait(false);
        var expected = CheckSize(response.Content, asset, MaxPackage);
        var folder = Path.Combine(Path.GetFullPath(directory), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, name);
        var partial = path + ".part";
        Directory.CreateDirectory(folder);
        bool created = false;
        try
        {
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await CopyVerifiedAsync(response.Content, file, expected, hash, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
            // Keep Windows download-origin protections on the final file, including ZIPs.
            if (OperatingSystem.IsWindows())
                await File.WriteAllTextAsync(partial + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n",
                    cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partial, path);
        }
        catch
        {
            try
            {
                if (created) File.Delete(partial);
                Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
        progress?.Report(100);
        return path;
    }

    private static ReleaseAsset? FindAsset(ReleaseInfo release, string name)
    {
        ReleaseAsset? found = null;
        foreach (var asset in release.Assets)
        {
            if (asset.Name != name) continue;
            if (found != null) throw new InvalidDataException();
            found = asset;
        }
        return found;
    }

    private static long? CheckSize(HttpContent content, ReleaseAsset? asset, int limit)
    {
        var size = content.Headers.ContentLength;
        if (size is <= 0 || size > limit || (size != null && asset != null && size != asset.Size) ||
            asset?.Size is <= 0 || asset?.Size > limit)
            throw new InvalidDataException();
        return asset?.Size ?? size;
    }

    private static string ParseDigest(string digest) =>
        digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71 && digest[7..].All(char.IsAsciiHexDigit)
            ? digest[7..] : throw new InvalidDataException();

    private async Task<string> ReadChecksumAsync(ReleaseInfo release, string name, CancellationToken token)
    {
        string sidecar = name + ".sha256";
        var asset = FindAsset(release, sidecar);
        using var response = await GetAsync(source.GetDownload(release.Tag, sidecar), token).ConfigureAwait(false);
        var expected = CheckSize(response.Content, asset, MaxChecksum);
        using var reader = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var bytes = new byte[MaxChecksum + 1];
        int read = await reader.ReadAtLeastAsync(bytes, bytes.Length, false, token).ConfigureAwait(false);
        if (read > MaxChecksum || expected.HasValue && read != expected) throw new InvalidDataException();
        if (asset?.Digest is { } digest && !Convert.ToHexString(SHA256.HashData(bytes.AsSpan(0, read)))
                .Equals(ParseDigest(digest), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        string line = Encoding.ASCII.GetString(bytes, 0, read);
        if (line.EndsWith("\r\n", StringComparison.Ordinal)) line = line[..^2];
        else if (line.EndsWith('\n')) line = line[..^1];
        if (line.Length < 66 || line[64..] != "  " + name) throw new InvalidDataException();
        return ParseDigest("sha256:" + line[..64]);
    }

    private static async Task CopyVerifiedAsync(HttpContent content, FileStream file, long? expected,
        string hash, IProgress<int>? progress, CancellationToken token)
    {
        using var reader = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long total = 0;
        int last = 0;
        progress?.Report(0);
        int count;
        while ((count = await reader.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            total += count;
            if (total > (expected ?? MaxPackage)) throw new InvalidDataException();
            digest.AppendData(buffer, 0, count);
            await file.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            if (expected is not long size) continue;
            int percent = (int)(total * 100 / size);
            if (percent > last && percent < 100) progress?.Report(last = percent);
        }
        if (total == 0 || expected.HasValue && total != expected ||
            !Convert.ToHexString(digest.GetHashAndReset()).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    private async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken token)
    {
        for (int redirects = 0; ; redirects++)
        {
            if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || redirects > 0 && !source.IsAssetHost(uri))
                throw new InvalidDataException();
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("PeriDock");
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                    HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                    throw new HttpRequestException("Unexpected response to update download.", null, response.StatusCode);
                if (redirects >= 4 || response.Headers.Location is not { } location ||
                    !Uri.TryCreate(uri, location, out var next)) throw new InvalidDataException();
                uri = next;
            }
        }
    }
}
