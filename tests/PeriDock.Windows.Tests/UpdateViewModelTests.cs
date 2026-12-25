using System.IO;
using System.Net;
using System.Net.Http;
using PeriDock.Application.Updates;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

internal sealed class TestReleases(params ReleaseInfo[] releases) : IReleaseSource
{
    public string Name => "GitHub";
    public int Requests { get; private set; }
    public Func<CancellationToken, Task<IReadOnlyList<ReleaseInfo>>>? Respond { get; set; }
    public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken token)
    {
        Requests++;
        return Respond?.Invoke(token) ?? Task.FromResult<IReadOnlyList<ReleaseInfo>>(releases);
    }

    public Uri GetPage(string? tag) => new($"https://example.org/{tag}");
    public bool IsAssetHost(Uri uri) => uri.Host == "example.org";
    public Uri GetDownload(string tag, string name) => new($"https://example.org/{tag}/{name}");
}

public sealed class UpdateViewModelTests
{
    [Theory]
    [InlineData("v1.0.0-preview.9", "本地版本较新", false)]
    [InlineData("v1.0.0-preview.10", "已是最新版本", false)]
    [InlineData("v1.0.0-preview.11", "发现新版本", true)]
    [InlineData("v1.0.0", "发现新版本", true)]
    public async Task OnlyNewerVersionsHaveAnUpdateAction(string tag, string status, bool canDownload)
    {
        var checks = new UpdateViewModel("1.0.0-preview.10", TimeProvider.System);
        var source = new TestReleases(new ReleaseInfo(tag, tag.Contains('-'), false));
        await checks.CheckAsync(source, false);
        Assert.Contains(status, checks.Status);
        Assert.Equal(tag[1..], checks.RemoteVersion);
        Assert.Equal(canDownload, checks.CanDownload);
        Assert.False(checks.Busy);
        Assert.NotEmpty(checks.LastCheck);
    }

    [Fact]
    public async Task AutomaticCheckIsOptionalCachedAndNeverBlocksManualRefresh()
    {
        var checks = new UpdateViewModel("1.0.0", TimeProvider.System) { Automatic = false };
        var source = new TestReleases();
        await checks.CheckAsync(source, false);
        Assert.Equal(0, source.Requests);
        await checks.CheckAsync(source, true);
        Assert.Contains("暂无", checks.Status);
        checks.Automatic = true;
        await checks.CheckAsync(source, false);
        Assert.Equal(1, source.Requests);
        await checks.CheckAsync(source, true);
        Assert.Equal(2, source.Requests);
    }

    [Fact]
    public async Task LeavingSettingsCancelsAndFailureCannotOfferAnOldDownload()
    {
        var panel = new PanelViewModel();
        panel.Navigate(settings: true);
        var checks = panel.Updates;
        var source = new TestReleases(new ReleaseInfo("v90.0.0", false, false));
        await checks.CheckAsync(source, true);
        Assert.True(checks.CanDownload);
        source.Respond = async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return [];
        };
        var first = checks.CheckAsync(source, true);
        Assert.True(checks.Busy);
        Assert.False(checks.CanDownload);
        await checks.CheckAsync(source, true);
        Assert.Equal(2, source.Requests);
        panel.Navigate();
        await first.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains("取消", checks.Status);
        source.Respond = _ => throw new HttpRequestException("test", null, HttpStatusCode.TooManyRequests);
        await checks.CheckAsync(source, true);
        Assert.Contains("限制", checks.Status);
        Assert.False(checks.CanDownload);
        Assert.Null(checks.Tag);
        Assert.True(checks.CanCheck);
    }

    [Fact]
    public async Task DownloadRevealsOnlyVerifiedFilesAndClearsWhenTheFileHasGone()
    {
        var temp = Directory.CreateTempSubdirectory("PeriDock-update-download-");
        try
        {
            const string tag = "v1.0.1";
            var checks = new UpdateViewModel("1.0.0", TimeProvider.System) { Kind = PackageKind.Portable };
            byte[] bytes = [42, 123, 45];
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            var source = new TestReleases(new ReleaseInfo(tag, false, false)
            {
                Assets = [new("PeriDock-1.0.1-win-x64-self-contained.zip", "sha256:" + hash, bytes.Length)]
            });
            await checks.CheckAsync(source, false);
            using var client = new HttpClient(new PackageResponse(bytes));
            await checks.DownloadAsync(new UpdateDownloader(client, source), temp.FullName);
            Assert.True(checks.Ready);
            Assert.False(checks.CanDownload);
            Assert.Equal(100, checks.Progress);
            Assert.Contains("校验通过", checks.Status);
            Assert.NotNull(checks.DownloadPath);
            File.Delete(checks.DownloadPath);
            await checks.CheckAsync(source, true);
            Assert.False(checks.Ready);
            Assert.True(checks.CanDownload);
        }
        finally { temp.Delete(true); }
    }

    private sealed class PackageResponse(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    [Fact]
    public void PortableFlavorsDoNotTurnIntoAnInstaller()
    {
        var temp = Directory.CreateTempSubdirectory("PeriDock-update-kind-");
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "Uninstall.exe"), "");
            Assert.Equal(PackageKind.FrameworkDependent, App.IdentifyPackage(temp.FullName));
            File.WriteAllText(Path.Combine(temp.FullName, "coreclr.dll"), "");
            Assert.Equal(PackageKind.Portable, App.IdentifyPackage(temp.FullName));
        }
        finally { temp.Delete(true); }
    }
}
