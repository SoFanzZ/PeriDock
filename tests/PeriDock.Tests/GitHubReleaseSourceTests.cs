using System.Net;
using System.Text.Json;
using PeriDock.Application.Updates;

namespace PeriDock.Tests;

public sealed class GitHubReleaseSourceTests
{
    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            send(request, token);
    }

    private static HttpClient RespondWith(string json) => new(new Stub((_, _) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) })));

    [Fact]
    public async Task UsesPublicReleaseListAndBuildsLinksFromFixedRepository()
    {
        const string body = """
            [{"tag_name":"v1.2.3-preview.10","prerelease":true,"draft":false,"assets":[
              {"name":"PeriDock.zip","size":123,"digest":"sha256:abc","browser_download_url":"https://example.org/a"},
              {"name":"PeriDock.zip.sha256","size":85}],"html_url":"https://example.org/b"},
             {"tag_name":"v2.0.0","prerelease":false,"draft":true,"assets":[]}]
            """;
        using var client = new HttpClient(new Stub((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://api.github.com/repos/SoFanzZ/PeriDock/releases?per_page=100", request.RequestUri?.AbsoluteUri);
            Assert.Equal("PeriDock", request.Headers.UserAgent.ToString());
            Assert.Equal("application/vnd.github+json", request.Headers.Accept.ToString());
            Assert.Null(request.Headers.Authorization);
            Assert.Null(request.Content);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }));
        var source = new GitHubReleaseSource(client);
        var releases = await source.GetReleasesAsync(CancellationToken.None);
        Assert.Equal(2, releases.Count);
        Assert.True(releases[1].Draft);
        var preview = releases[0];
        Assert.True(preview.Prerelease);
        Assert.False(preview.Draft);
        Assert.Equal(new ReleaseAsset("PeriDock.zip", "sha256:abc", 123), preview.Assets[0]);
        Assert.Null(preview.Assets[1].Digest);
        Assert.Equal("https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.3-preview.10",
            source.GetPage(preview.Tag).AbsoluteUri);
        Assert.Equal("https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.3-preview.10/PeriDock.zip",
            source.GetDownload(preview.Tag, preview.Assets[0].Name).AbsoluteUri);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("v1/../../other")]
    [InlineData("v1\\file")]
    [InlineData("v1%2Ftag")]
    [InlineData("v1?#")]
    [InlineData("https://example.org")]
    public void RejectsUnsafeSegmentsInBothTagAndAsset(string segment)
    {
        using var client = RespondWith("[]");
        var source = new GitHubReleaseSource(client);
        Assert.Throws<ArgumentException>(() => source.GetPage(segment));
        Assert.Throws<ArgumentException>(() => source.GetDownload(segment, "PeriDock.zip"));
        Assert.Throws<ArgumentException>(() => source.GetDownload("v1.2.3", segment));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task KeepsFailureStatusForTheCaller(HttpStatusCode status)
    {
        using var client = new HttpClient(new Stub((_, _) => Task.FromResult(new HttpResponseMessage(status))));
        var source = new GitHubReleaseSource(client);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => source.GetReleasesAsync(CancellationToken.None));
        Assert.Equal(status, error.StatusCode);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("{")]
    [InlineData("""[{"tag_name":"v1.0.0","draft":false,"assets":[]}]""")]
    [InlineData("""[{"tag_name":"v1.0.0","prerelease":false,"draft":false,"assets":null}]""")]
    [InlineData("""[{"tag_name":"v1.0.0","prerelease":false,"draft":false,"assets":[{"name":"p.zip"}]}]""")]
    [InlineData("""[{"tag_name":"v1.0.0","prerelease":true,"prerelease":false,"draft":false,"assets":[]}]""")]
    public async Task MalformedFeedDoesNotLookLikeACurrentVersion(string json)
    {
        using var client = RespondWith(json);
        var source = new GitHubReleaseSource(client);
        await Assert.ThrowsAsync<JsonException>(() => source.GetReleasesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AnonymousApiLimitFallsBackToTheRepositoryFeedOnly()
    {
        int requests = 0;
        using var client = new HttpClient(new Stub((request, _) =>
        {
            if (++requests == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            Assert.Equal("https://github.com/SoFanzZ/PeriDock/releases.atom", request.RequestUri?.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                <feed xmlns="http://www.w3.org/2005/Atom">
                  <entry><link rel="alternate" href="https://github.com/SoFanzZ/PeriDock/releases/tag/v0.4.0-preview.2"/></entry>
                  <entry><link rel="alternate" href="https://github.com/SoFanzZ/PeriDock/releases/tag/v0.3.1"/></entry>
                </feed>
                """) });
        }));
        var feed = await new GitHubReleaseSource(client).GetReleasesAsync(default);
        Assert.Equal(2, requests);
        Assert.Equal("v0.4.0-preview.2", ReleaseSelector.Select("0.4.0-preview.1", feed)?.Release.Tag);
        Assert.Equal("v0.3.1", ReleaseSelector.Select("0.3.0", feed)?.Release.Tag);
        Assert.Empty(feed[0].Assets);
    }

    [Theory]
    [InlineData("https://github.com/another/PeriDock/releases/tag/v9.0.0")]
    [InlineData("http://github.com/SoFanzZ/PeriDock/releases/tag/v9.0.0")]
    public async Task FeedCannotSwitchRepositories(string url)
    {
        using var client = new HttpClient(new Stub((request, _) => Task.FromResult(
            request.RequestUri!.Host == "api.github.com" ? new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    $"""<feed xmlns="http://www.w3.org/2005/Atom"><entry><link rel="alternate" href="{url}"/></entry></feed>""") })));
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubReleaseSource(client).GetReleasesAsync(default));
    }

    [Fact]
    public async Task CapsResponseEvenWithoutContentLength()
    {
        using var client = new HttpClient(new Stub((_, _) =>
        {
            var content = new ByteArrayContent(new byte[4 * 1024 * 1024 + 1]);
            content.Headers.ContentLength = null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        var source = new GitHubReleaseSource(client);
        await Assert.ThrowsAsync<HttpRequestException>(() => source.GetReleasesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ForwardsCancellationToTheInFlightRequest()
    {
        using var stop = new CancellationTokenSource();
        using var client = new HttpClient(new Stub((_, token) =>
        {
            stop.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        }));
        var source = new GitHubReleaseSource(client);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetReleasesAsync(stop.Token));
    }
}
