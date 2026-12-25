using System.Net;
using System.Security.Cryptography;
using System.Text;
using PeriDock.Application.Updates;

namespace PeriDock.Tests;

public sealed class UpdateDownloaderTests : IDisposable
{
    private const string Tag = "v0.4.0-preview.10";
    private const string Prefix = "PeriDock-0.4.0-preview.10-win-x64-";
    private const string Zip = Prefix + "self-contained.zip";
    private static readonly byte[] Payload = "synthetic update"u8.ToArray();
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Payload));
    private readonly string directory = Directory.CreateTempSubdirectory("PeriDock-update-test-").FullName;
    public void Dispose() => Directory.Delete(directory, recursive: true);

    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }

    private sealed class ProgressSink(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private static HttpResponseMessage Content(byte[] bytes) => new() { Content = new ByteArrayContent(bytes) };
    private static HttpResponseMessage Redirect(string url) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(url) } };
    private static UpdateDownloader Create(HttpClient client) =>
        new(client, new GitHubReleaseSource(client));
    private static ReleaseMatch Match(params ReleaseAsset[] assets) =>
        new(new ReleaseInfo(Tag, true, false) { Assets = assets }, VersionRelation.NewerAvailable);

    [Theory]
    [InlineData(PackageKind.Installer, "setup.exe")]
    [InlineData(PackageKind.Portable, "self-contained.zip")]
    [InlineData(PackageKind.FrameworkDependent, "desktop-runtime.zip")]
    public async Task DownloadsTheMatchingAssetWithoutOverwritingExistingFiles(PackageKind kind, string suffix)
    {
        var name = Prefix + suffix;
        var match = Match(new ReleaseAsset(name, "sha256:" + Hash, Payload.Length));
        var existing = Path.Combine(directory, name);
        await File.WriteAllTextAsync(existing, "old");
        using var client = new HttpClient(new Handler(uri =>
        {
            if (uri.Host == "release-assets.githubusercontent.com") return Content(Payload);
            Assert.Equal($"https://github.com/SoFanzZ/PeriDock/releases/download/{Tag}/{name}", uri.AbsoluteUri);
            return Redirect("https://release-assets.githubusercontent.com/asset");
        }));
        var updates = new List<int>();
        var path = await Create(client).DownloadAsync(match, kind, directory, new ProgressSink(updates.Add), default);
        Assert.Equal(name, Path.GetFileName(path));
        Assert.Equal(directory, Directory.GetParent(Path.GetDirectoryName(path)!)!.FullName);
        Assert.Equal("old", await File.ReadAllTextAsync(existing));
        Assert.Equal(Payload, await File.ReadAllBytesAsync(path));
        Assert.Equal([0, 100], updates);
        if (OperatingSystem.IsWindows())
            Assert.Equal("[ZoneTransfer]\r\nZoneId=3\r\n", await File.ReadAllTextAsync(path + ":Zone.Identifier"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingDigestUsesExactChecksumFile(bool hasMetadata)
    {
        var sidecar = Encoding.ASCII.GetBytes($"{Hash}  {Zip}\r\n");
        string hash = "sha256:" + Convert.ToHexString(SHA256.HashData(sidecar));
        var match = hasMetadata ? Match(new(Zip, null, Payload.Length), new(Zip + ".sha256", hash, sidecar.Length)) : Match();
        using var client = new HttpClient(new Handler(uri => Content(uri.Segments[^1] switch
        {
            Zip + ".sha256" => sidecar, Zip => Payload, _ => throw new InvalidOperationException()
        })));
        var path = await Create(client).DownloadAsync(match, PackageKind.Portable, directory, null, default);
        Assert.Equal(Payload, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task BadMetadataIsRejectedBeforeAnyRequest()
    {
        using var client = new HttpClient(new Handler(_ => throw new InvalidOperationException()));
        var match = Match();
        var invalid = new[]
        {
            match with { Relation = VersionRelation.LocalNewer },
            match with { Relation = VersionRelation.Current },
            match with { Release = match.Release with { Draft = true } },
            match with { Release = match.Release with { Tag = "../outside" } },
            Match(new ReleaseAsset(Zip + ".other", null, Payload.Length)),
            Match(new ReleaseAsset(Zip, "sha512:" + Hash, Payload.Length)),
            Match(new ReleaseAsset(Zip, "sha256:" + new string('x', 64), Payload.Length)),
            Match(new ReleaseAsset(Zip, null, 0)),
            Match(new ReleaseAsset(Zip, null, 201 * 1024 * 1024))
        };
        foreach (var item in invalid)
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Create(client).DownloadAsync(item, PackageKind.Portable, directory, null, default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
    }

    [Fact]
    public async Task InvalidChecksumsAndTruncatedTransfersLeaveNoFile()
    {
        foreach (var text in new[] { Hash + "  other.zip", Hash + "  " + Zip + "\nextra", new string('a', 513) })
        {
            using var bad = new HttpClient(new Handler(_ => Content(Encoding.ASCII.GetBytes(text))));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Create(bad).DownloadAsync(Match(), PackageKind.Portable, directory, null, default));
        }
        var match = Match(new ReleaseAsset(Zip, "sha256:" + Hash, Payload.Length));
        foreach (int size in new[] { Payload.Length, Payload.Length - 1, Payload.Length + 1 })
        {
            using var client = new HttpClient(new Handler(_ =>
            {
                var response = Content(new byte[size]);
                response.Content.Headers.ContentLength = Payload.Length;
                return response;
            }));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Create(client).DownloadAsync(match, PackageKind.Portable, directory, null, default));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
    }

    [Theory]
    [InlineData("http://release-assets.githubusercontent.com/asset", 1)]
    [InlineData("https://release-assets.githubusercontent.com:8443/asset", 1)]
    [InlineData("https://name@release-assets.githubusercontent.com/asset", 1)]
    [InlineData("https://other.example.org/asset", 1)]
    [InlineData("https://release-assets.githubusercontent.com/loop", 5)]
    public async Task RejectsUnexpectedOrExcessiveRedirects(string location, int expectedRequests)
    {
        int count = 0;
        using var client = new HttpClient(new Handler(_ => { count++; return Redirect(location); }));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Create(client).DownloadAsync(Match(), PackageKind.Portable, directory, null, default));
        Assert.Equal(expectedRequests, count);
    }

    [Fact]
    public async Task FailedRequestAndMidStreamCancellationLeaveNoDownloads()
    {
        using var missing = new HttpClient(new Handler(_ => new(HttpStatusCode.NotFound)));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            Create(missing).DownloadAsync(Match(), PackageKind.Portable, directory, null, default));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);

        var data = new byte[150000];
        using var client = new HttpClient(new Handler(_ => Content(data)));
        using var stop = new CancellationTokenSource();
        var progress = new ProgressSink(percent =>
        {
            if (percent > 0)
            {
                Assert.Single(Directory.EnumerateFiles(directory, "*.part", SearchOption.AllDirectories));
                stop.Cancel();
            }
        });
        var match = Match(new ReleaseAsset(Zip, "sha256:" + Hash, data.Length));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Create(client).DownloadAsync(match, PackageKind.Portable, directory, progress, stop.Token));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
    }
}
