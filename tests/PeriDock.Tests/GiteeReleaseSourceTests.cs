using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PeriDock.Application.Updates;

namespace PeriDock.Tests;

public sealed class GiteeReleaseSourceTests
{
    private const string Package = "PeriDock-1.0.0-win-x64-desktop-runtime.zip";
    private sealed class Handler(Func<Uri, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Null(request.Headers.Authorization);
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(send(request.RequestUri!));
        }
    }

    private static HttpResponseMessage Feed(string json) => new() { Content = new StringContent(json) };

    [Fact]
    public async Task DisabledMirrorNeverContactsGiteeAndEnabledFeedRequiresCompleteSidecarPairs()
    {
        using var client = new HttpClient(new Handler(url =>
        {
            Assert.Equal("https://gitee.com/api/v5/repos/SoFanzZ/PeriDock/releases?per_page=100", url.AbsoluteUri);
            return Feed($$"""
                [
                  {"tag_name":"v1.0.0","prerelease":false,"assets":[
                    {"name":"{{Package}}","browser_download_url":"https://example.org/ignored"},
                    {"name":"{{Package}}.sha256"},{"name":"archive.zip"}]},
                  {"tag_name":"v1.0.1","prerelease":false,"assets":[{"name":"{{Package}}"}]},
                  {"tag_name":"v2.0.0","prerelease":false,"draft":true,"assets":[]}
                ]
                """);
        }));
        Assert.IsType<GitHubReleaseSource>(new ReleaseSources(client, false).Select(true));
        var provider = new ReleaseSources(client, true).Select(true);
        var release = Assert.Single(await provider.GetReleasesAsync(default));
        Assert.Equal(2, release.Assets.Count);
        Assert.True(release.RequireChecksum);
        Assert.Null(release.Assets[0].Size);
        Assert.Equal($"https://gitee.com/SoFanzZ/PeriDock/releases/download/v1.0.0/{Package}",
            provider.GetDownload(release.Tag, Package).AbsoluteUri);
        Assert.False(provider.IsAssetHost(new("https://gitee.com.example.org/")));
        Assert.Throws<ArgumentException>(() => provider.GetPage("../bad"));
        Assert.Throws<ArgumentException>(() => provider.GetDownload("v1.0.0", "file%2Ftest"));
        Assert.Equal(VersionRelation.LocalNewer, ReleaseSelector.Select("1.0.1", [release])?.Relation);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""[{"tag_name":"v1.0.0","assets":[]}]""")]
    [InlineData("""[{"tag_name":"v1.0.0","prerelease":false,"assets":[null]}]""")]
    [InlineData("""[{"tag_name":"v1.0.0","prerelease":false,"assets":[{"name":"x"},{"name":"x"}]}]""")]
    public async Task RejectsAmbiguousMirrorData(string json)
    {
        using var client = new HttpClient(new Handler(_ => Feed(json)));
        await Assert.ThrowsAsync<JsonException>(() => new GiteeReleaseSource(client).GetReleasesAsync(default));
    }

    [Fact]
    public async Task MirrorDigestMustAlsoMatchTheKnownOriginBeforeAnyPackageIsFetched()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-mirror-");
        try
        {
            var actual = Convert.ToHexString(SHA256.HashData("new"u8));
            var old = Convert.ToHexString(SHA256.HashData("old"u8));
            var mirror = new ReleaseInfo("v1.0.0", false, false)
            {
                Assets = [new(Package, null, null), new(Package + ".sha256", null, null)]
            };
            var origin = mirror with
            {
                Assets = [new(Package, "sha256:" + old, 3), new(Package + ".sha256", null, null)]
            };
            var combined = GiteeReleaseSource.WithOrigin(mirror, origin);
            var match = new ReleaseMatch(combined, VersionRelation.NewerAvailable);
            using var client = new HttpClient(new Handler(url =>
            {
                Assert.EndsWith(".sha256", url.AbsoluteUri);
                return new() { Content = new ByteArrayContent(Encoding.ASCII.GetBytes($"{actual}  {Package}\n")) };
            }));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new UpdateDownloader(client, new GiteeReleaseSource(client)).DownloadAsync(match,
                    PackageKind.FrameworkDependent, directory.FullName, null, default));
            Assert.Empty(directory.GetFileSystemInfos());
            Assert.Throws<InvalidDataException>(() => GiteeReleaseSource.WithOrigin(mirror, origin with { Tag = "v2.0.0" }));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task TemporaryDownloadFailureCanRecoverOnceAndModifiedLocalBytesFailVerification()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-update-retry-");
        try
        {
            int attempts = 0;
            var hash = Convert.ToHexString(SHA256.HashData("new"u8));
            var release = new ReleaseInfo("v1.0.0", false, false)
            { Assets = [new(Package, "sha256:" + hash, 3)] };
            using var client = new HttpClient(new Handler(_ => ++attempts == 1
                ? new(HttpStatusCode.BadGateway) : new() { Content = new ByteArrayContent("new"u8.ToArray()) }));
            var downloaded = await new UpdateDownloader(client, new GitHubReleaseSource(client))
                .DownloadVerifiedAsync(new(release, VersionRelation.NewerAvailable), PackageKind.FrameworkDependent,
                    directory.FullName, null, default);
            Assert.Equal(2, attempts);
            Assert.True(await downloaded.IsIntactAsync(release, default));
            await File.WriteAllTextAsync(downloaded.Path, "old");
            Assert.False(await downloaded.IsIntactAsync(release, default));
        }
        finally { directory.Delete(true); }
    }
}
