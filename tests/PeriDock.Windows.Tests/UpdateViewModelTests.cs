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
    [InlineData(1, 0, 1)]
    [InlineData(3, 6, 1)]
    [InlineData(5, 30, 1)]
    [InlineData(6, 30, 0)]
    public async Task LoginUsesBoundedLocalChecksAndAtMostOneRemoteRequest(int onlineAfter, int elapsed, int requests)
    {
        int local = 0;
        var waited = TimeSpan.Zero;
        var model = new UpdateViewModel("1.0.0", TimeProvider.System);
        var source = new TestReleases(new ReleaseInfo("v1.0.1", false, false));
        Task<bool> Wait(CancellationToken token) => StartupNetwork.WaitAsync(
            () => ++local >= onlineAfter, (period, _) => { waited += period; return Task.CompletedTask; }, token);
        await model.CheckAsync(source, false, Wait);
        await model.CheckAsync(source, false, Wait);
        Assert.Equal(TimeSpan.FromSeconds(elapsed), waited);
        Assert.Equal(Math.Min(onlineAfter, 5), local);
        Assert.Equal(requests, source.Requests);
        Assert.Equal(requests != 0, model.HasUpdate);
        if (requests == 0) Assert.Contains("网络不可用", model.Status);
        Assert.True(model.CanCheck);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("manual")]
    [InlineData("source")]
    [InlineData("exit")]
    public async Task DelayedConnectivityCannotOverrideAnExplicitUserDecision(string action)
    {
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new UpdateViewModel("1.0.0", TimeProvider.System);
        var source = new TestReleases(new ReleaseInfo("v1.0.2", false, false));
        CancellationToken waiting = default;
        var start = model.CheckAsync(source, false, token => { waiting = token; return ready.Task; });
        Assert.Equal(0, source.Requests);
        Assert.Contains("等待网络", model.Status);
        Assert.True(model.CanCheck);
        model.CancelManualCheck();
        Assert.False(waiting.IsCancellationRequested);
        switch (action)
        {
            case "disable": model.CheckOnStartup = false; break;
            case "manual": await model.CheckAsync(source, true); break;
            case "source":
                using (var http = new HttpClient()) model.SelectSource(new GiteeReleaseSource(http));
                break;
            default: model.Cancel(); break;
        }
        await start.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(waiting.IsCancellationRequested);
        string after = model.Status;
        ready.SetResult(true);
        await model.CheckAsync(source, false);
        Assert.Equal(action == "manual" ? 1 : 0, source.Requests);
        Assert.Equal(action == "manual", model.HasUpdate);
        Assert.Equal(after, model.Status);
        if (action == "source") Assert.True(model.UseMirror);
    }

    [Fact]
    public async Task NetworkReadinessDoesNotRetryAnHttpFailureOrBlockCancellationDuringTheRequest()
    {
        var source = new TestReleases { Respond = _ => throw new HttpRequestException("offline") };
        var checks = new UpdateViewModel("1.0.0", TimeProvider.System);
        await checks.CheckAsync(source, false, token => StartupNetwork.WaitAsync(
            () => throw new System.Net.NetworkInformation.NetworkInformationException(), Task.Delay, token));
        Assert.Contains("暂时无法连接", checks.Status);
        await checks.CheckAsync(source, false);
        Assert.Equal(1, source.Requests);
        source.Respond = async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return [];
        };
        var next = new UpdateViewModel("1.0.0", TimeProvider.System);
        var pending = next.CheckAsync(source, false, _ => Task.FromResult(true));
        Assert.True(next.Busy);
        next.CheckOnStartup = false;
        await pending.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("已取消", next.Status);
        Assert.Equal(2, source.Requests);
        Assert.False(next.Busy);
    }

    [Fact]
    public async Task StartupOptOutSkipsTheInterfaceProbeAndManualRequestsSkipLoginWaits()
    {
        var model = new UpdateViewModel("1.0.0", TimeProvider.System) { CheckOnStartup = false };
        var source = new TestReleases();
        static Task<bool> Unexpected(CancellationToken token) => throw new InvalidOperationException();
        await model.CheckAsync(source, false, Unexpected);
        await model.CheckAsync(source, true, Unexpected);
        Assert.Equal(1, source.Requests);
    }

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
        Assert.Equal(canDownload, checks.HasUpdate);
        Assert.False(checks.Busy);
        Assert.NotEmpty(checks.LastCheck);
    }

    [Fact]
    public async Task StartupCheckIsOptionalAndDoesNotBlockManualRefresh()
    {
        var checks = new UpdateViewModel("1.0.0", TimeProvider.System) { CheckOnStartup = false };
        var source = new TestReleases();
        await checks.CheckAsync(source, false);
        Assert.Equal(0, source.Requests);
        await checks.CheckAsync(source, true);
        Assert.Contains("暂无", checks.Status);
        checks.CheckOnStartup = true;
        await checks.CheckAsync(source, false);
        Assert.Equal(1, source.Requests);
        await checks.CheckAsync(source, true);
        Assert.Equal(2, source.Requests);
    }

    [Fact]
    public async Task StartupFinishesWhileNavigatingAndNeverRepeatsUntilRestart()
    {
        var vm = new PanelViewModel();
        var result = new TaskCompletionSource<IReadOnlyList<ReleaseInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new TestReleases { Respond = token => result.Task.WaitAsync(token) };
        var startup = vm.Updates.CheckAsync(source, manual: false);
        vm.Navigate(settings: true);
        vm.Navigate(manage: true);
        vm.Updates.CancelManualCheck();
        Assert.True(vm.Updates.Busy);
        Assert.False(vm.Updates.HasUpdate);
        result.SetResult([new ReleaseInfo("v99.0.0", false, false)]);
        await startup;
        Assert.True(vm.Updates.HasUpdate);
        Assert.Equal("有新版本", vm.Updates.Badge);
        Assert.Contains("99.0.0", vm.Updates.BadgeHint);
        vm.Navigate();
        await vm.Updates.CheckAsync(source, manual: false);
        Assert.Equal(1, source.Requests);
        source.Respond = null;
        await vm.Updates.CheckAsync(source, manual: true);
        Assert.Equal(2, source.Requests);
        Assert.False(vm.Updates.HasUpdate);
        await new PanelViewModel().Updates.CheckAsync(source, manual: false);
        Assert.Equal(3, source.Requests);
    }

    [Fact]
    public async Task CancelledOrFailedStartupIsQuietWithoutRetryingOnNavigation()
    {
        var vm = new PanelViewModel();
        var source = new TestReleases
        {
            Respond = async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return [];
            }
        };
        var check = vm.Updates.CheckAsync(source, manual: false);
        vm.Updates.CancelStartupCheck();
        await check.WaitAsync(TimeSpan.FromSeconds(3));
        vm.Navigate(settings: true);
        await vm.Updates.CheckAsync(source, manual: false);
        Assert.False(vm.Updates.HasUpdate);
        Assert.False(vm.HasNotice);
        Assert.Equal(1, source.Requests);
        source.Respond = _ => throw new HttpRequestException("offline");
        var restarted = new PanelViewModel();
        await restarted.Updates.CheckAsync(source, manual: false);
        await restarted.Updates.CheckAsync(source, manual: false);
        Assert.False(restarted.Updates.HasUpdate);
        Assert.False(restarted.HasNotice);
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
            Assert.True(checks.HasUpdate);
            Assert.Equal("更新已就绪", checks.Badge);
            Assert.False(checks.CanDownload);
            Assert.Equal(100, checks.Progress);
            Assert.Contains("校验通过", checks.Status);
            Assert.NotNull(checks.DownloadPath);
            Assert.True(await checks.VerifyReadyAsync());
            await File.WriteAllBytesAsync(checks.DownloadPath, [42, 123, 48]);
            Assert.False(await checks.VerifyReadyAsync());
            Assert.False(checks.Ready);
            Assert.Contains("重新下载", checks.Status);
            await checks.DownloadAsync(new UpdateDownloader(client, source), temp.FullName);
            Assert.True(checks.Ready);
            File.Delete(checks.DownloadPath!);
            await checks.CheckAsync(source, true);
            Assert.False(checks.Ready);
            Assert.True(checks.CanDownload);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task SwitchingFromANewerOriginToALaggingMirrorCannotOfferAnOlderDownload()
    {
        var checks = new UpdateViewModel("1.0.0", TimeProvider.System);
        using var origin = new HttpClient(new PackageResponse(
            """[{"tag_name":"v1.1.1","draft":false,"prerelease":false,"assets":[]}]"""u8.ToArray()));
        await checks.CheckAsync(new GitHubReleaseSource(origin), true);
        Assert.True(checks.HasUpdate);
        using var replica = new HttpClient(new PackageResponse(
            """[{"tag_name":"v1.0.1","prerelease":false,"assets":[{"name":"PeriDock-1.0.1.zip"},{"name":"PeriDock-1.0.1.zip.sha256"}]}]"""u8.ToArray()));
        var mirror = new GiteeReleaseSource(replica);
        checks.SelectSource(mirror);
        Assert.False(checks.HasUpdate);
        Assert.True(checks.UseMirror);
        await checks.CheckAsync(mirror, true);
        Assert.Contains("镜像版本落后", checks.Status);
        Assert.False(checks.CanDownload);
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
