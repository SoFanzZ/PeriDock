using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Xml;
using PeriDock.Application.Updates;

namespace PeriDock.Desktop.ViewModels;

public sealed class UpdateViewModel : INotifyPropertyChanged
{
    private readonly TimeProvider clock;
    private readonly string localVersion;
    private bool startupHandled;
    private CancellationTokenSource? networkWait;
    private CancellationTokenSource? operation;
    private ReleaseMatch? match;
    private enum Activity { Startup, Manual, Download, Verify }
    private ReleaseInfo? origin;
    private VerifiedDownload? verified;
    private Activity activity;
    private string status = "尚未检查";
    internal UpdateViewModel(string localVersion, TimeProvider clock)
    {
        this.localVersion = localVersion;
        this.clock = clock;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CheckOnStartup
    {
        get;
        set
        {
            field = value;
            if (!value) CancelStartupCheck();
        }
    } = true;
    public bool MirrorAvailable { get; internal set; }
    public bool UseMirror => SourceName == "Gitee";
    internal void SelectSource(IReleaseSource source)
    {
        if (Busy || source.Name == SourceName) return;
        StopWaiting();
        SourceName = source.Name;
        match = null;
        verified = null;
        LastCheck = "";
        status = "已切换更新源，请检查更新。";
        Refresh();
    }
    public bool Busy => operation != null;
    public bool CanCheck => !Busy;
    public bool HasUpdate => match?.Relation == VersionRelation.NewerAvailable;
    public string Badge => Ready ? "更新已就绪" : Downloading ? "正在下载" : "有新版本";
    public string BadgeHint => $"查看 {SourceName} 版本 {RemoteVersion}";
    public bool CanDownload => !Busy && HasUpdate && !Ready;
    public bool Ready => DownloadPath != null && HasUpdate && downloadedTag == Tag;
    public bool Downloading => Busy && activity == Activity.Download;
    public int Progress { get; private set; }
    public string Status => status;
    public string SourceName { get; private set; } = "GitHub";
    public string RemoteVersion => match == null ? "—" : match.Release.Tag.TrimStart('v', 'V');
    public string LastCheck { get; private set; } = "";
    public string DownloadLabel => Kind == PackageKind.Installer ? "下载安装包" : "下载便携版";
    internal PackageKind Kind { get; set; }
    internal string? DownloadPath => verified?.Path;
    internal string? Tag => match?.Release.Tag;
    internal Task Pending { get; private set; } = Task.CompletedTask;

    internal Task CheckAsync(IReleaseSource source, bool manual, Func<CancellationToken, Task<bool>>? waitForNetwork = null)
    {
        if (!manual)
        {
            if (startupHandled) return Task.CompletedTask;
            startupHandled = true;
            if (!CheckOnStartup) return Task.CompletedTask;
        }
        if (Busy) return Task.CompletedTask;
        if (manual) StopWaiting();
        SelectSource(source);
        return Pending = !manual && waitForNetwork != null
            ? CheckWhenOnlineAsync(source, waitForNetwork) : CheckNowAsync(source, manual);
    }

    private async Task CheckWhenOnlineAsync(IReleaseSource source, Func<CancellationToken, Task<bool>> waitForNetwork)
    {
        using var wait = new CancellationTokenSource();
        networkWait = wait;
        status = "正在等待网络连接…";
        Refresh();
        try
        {
            bool ready = await waitForNetwork(wait.Token).WaitAsync(wait.Token);
            if (networkWait != wait || wait.IsCancellationRequested || !CheckOnStartup) return;
            networkWait = null;
            if (ready) await CheckNowAsync(source, manual: false);
            else
            {
                status = "启动时网络不可用，联网后可点“检查更新”。";
                Refresh();
            }
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested) { }
        finally
        {
            if (networkWait == wait) networkWait = null;
        }
    }

    private void StopWaiting()
    {
        if (networkWait is not { } wait) return;
        networkWait = null;
        wait.Cancel();
        status = "已取消";
        Refresh();
    }

    private Task CheckNowAsync(IReleaseSource source, bool manual)
    {
        match = null;
        LastCheck = "";
        status = "正在检查更新…";
        return RunAsync(manual ? Activity.Manual : Activity.Startup, async token =>
        {
            var releases = await source.GetReleasesAsync(token);
            token.ThrowIfCancellationRequested();
            var selected = ReleaseSelector.Select(localVersion, releases);
            bool behind = false;
            if (source is GitHubReleaseSource) origin = selected?.Release;
            if (source is GiteeReleaseSource && origin != null && selected != null)
            {
                if (selected.Release.Tag == origin.Tag)
                    selected = selected with { Release = GiteeReleaseSource.WithOrigin(selected.Release, origin) };
                else behind = ReleaseSelector.Select(selected.Release.Tag, [origin])?.Relation == VersionRelation.NewerAvailable;
            }
            if (selected?.Relation != VersionRelation.NewerAvailable || downloadedTag != selected.Release.Tag ||
                verified != null && !await verified.IsIntactAsync(selected.Release, token))
                verified = null;
            token.ThrowIfCancellationRequested();
            match = behind ? null : selected;
            status = behind ? "镜像版本落后，请切回 GitHub 或稍后再试。" : match?.Relation switch
            {
                VersionRelation.Current => "已是最新版本",
                VersionRelation.LocalNewer => "本地版本较新，无需更新",
                VersionRelation.NewerAvailable => "发现新版本",
                _ => "暂无适用于当前版本的发布"
            };
            if (Ready) status = ReadyHint;
            LastCheck = clock.GetLocalNow().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        });
    }

    private string? downloadedTag;
    private string ReadyHint => Kind == PackageKind.Installer
        ? "SHA-256 校验通过。退出后双击安装包升级。"
        : "SHA-256 校验通过。退出后解压到新目录，运行 PeriDock.exe。";

    internal Task DownloadAsync(UpdateDownloader downloader, string directory)
    {
        if (!CanDownload || match is not { } selected) return Task.CompletedTask;
        Progress = 0;
        status = "正在下载更新…";
        return Pending = RunAsync(Activity.Download, async token =>
        {
            var progress = new Progress<int>(value =>
            {
                if (!Downloading || token.IsCancellationRequested || Progress >= value) return;
                Progress = value;
                status = value < 100 ? $"正在下载更新 · {value}%" : "正在完成校验…";
                Refresh();
            });
            verified = await downloader.DownloadVerifiedAsync(selected, Kind, directory, progress, token);
            downloadedTag = selected.Release.Tag;
            Progress = 100;
            status = ReadyHint;
        });
    }

    internal async Task<bool> VerifyReadyAsync()
    {
        if (!Ready || Busy || verified == null || match == null) return false;
        bool intact = false;
        status = "正在复核本地更新包…";
        await (Pending = RunAsync(Activity.Verify, async token =>
        {
            intact = await verified.IsIntactAsync(match.Release, token);
            if (!intact) verified = null;
            status = intact ? ReadyHint : "本地更新包已丢失或发生变化，请重新下载。";
        }));
        return intact && Ready;
    }

    internal void Cancel()
    {
        StopWaiting();
        operation?.Cancel();
    }

    internal void CancelManualCheck()
    {
        if (activity == Activity.Manual) Cancel();
    }

    internal void CancelStartupCheck()
    {
        StopWaiting();
        if (activity == Activity.Startup) operation?.Cancel();
    }

    private async Task RunAsync(Activity action, Func<CancellationToken, Task> run)
    {
        bool download = action == Activity.Download;
        using var stop = new CancellationTokenSource();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        timeout.CancelAfter(download ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(15));
        operation = stop;
        activity = action;
        Refresh();
        try { await run(timeout.Token); }
        catch (OperationCanceledException)
        {
            status = stop.IsCancellationRequested ? "已取消" : "连接超时，请重试或查看发布页。";
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            status = $"{SourceName} 暂时限制访问，请稍后重试。";
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            status = download ? "发布文件暂不可用，请打开发布页查看。" : $"{SourceName} 发布源暂不可用。";
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or XmlException)
        {
            status = download ? "更新包或校验信息不匹配，请查看发布页。" : "无法确认发布信息，请稍后重试。";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            status = download ? "下载失败，请检查网络和磁盘空间，或从发布页下载。" : $"暂时无法连接 {SourceName}，请重试。";
        }
        finally
        {
            operation = null;
            Refresh();
        }
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new(string.Empty));
}
