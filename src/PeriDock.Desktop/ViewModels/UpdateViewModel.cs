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
    private long? checkedAt;
    private CancellationTokenSource? operation;
    private ReleaseMatch? match;
    private bool downloading;
    private string status = "尚未检查";
    internal UpdateViewModel(string localVersion, TimeProvider clock)
    {
        this.localVersion = localVersion;
        this.clock = clock;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool Automatic { get; set; } = true;
    public bool Busy => operation != null;
    public bool CanCheck => !Busy;
    public bool CanDownload => !Busy && match?.Relation == VersionRelation.NewerAvailable && !Ready;
    public bool Ready => DownloadPath != null && match?.Relation == VersionRelation.NewerAvailable && downloadedTag == Tag;
    public bool Downloading => Busy && downloading;
    public int Progress { get; private set; }
    public string Status => status;
    public string SourceName { get; private set; } = "GitHub";
    public string RemoteVersion => match == null ? "—" : match.Release.Tag.TrimStart('v', 'V');
    public string LastCheck { get; private set; } = "";
    public string DownloadLabel => Kind == PackageKind.Installer ? "下载安装包" : "下载便携版";
    internal PackageKind Kind { get; set; }
    internal string? DownloadPath { get; private set; }
    internal string? Tag => match?.Release.Tag;
    internal Task Pending { get; private set; } = Task.CompletedTask;

    internal Task CheckAsync(IReleaseSource source, bool manual)
    {
        if (Busy || (!manual && (!Automatic || (checkedAt is long stamp &&
            clock.GetElapsedTime(stamp) < TimeSpan.FromMinutes(5))))) return Task.CompletedTask;
        SourceName = source.Name;
        match = null;
        LastCheck = "";
        checkedAt = null;
        status = "正在检查更新…";
        return Pending = RunAsync(false, async token =>
        {
            var releases = await source.GetReleasesAsync(token);
            token.ThrowIfCancellationRequested();
            match = ReleaseSelector.Select(localVersion, releases);
            status = match?.Relation switch
            {
                VersionRelation.Current => "已是最新版本",
                VersionRelation.LocalNewer => "本地版本较新，无需更新",
                VersionRelation.NewerAvailable => "发现新版本",
                _ => "暂无适用于当前版本的发布"
            };
            if (match?.Relation != VersionRelation.NewerAvailable || DownloadPath == null ||
                !File.Exists(DownloadPath) || downloadedTag != match.Release.Tag)
                DownloadPath = null;
            if (Ready) status = ReadyHint;
            LastCheck = clock.GetLocalNow().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            checkedAt = clock.GetTimestamp();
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
        return Pending = RunAsync(true, async token =>
        {
            var progress = new Progress<int>(value =>
            {
                if (!Downloading || token.IsCancellationRequested || Progress >= value) return;
                Progress = value;
                status = value < 100 ? $"正在下载更新 · {value}%" : "正在完成校验…";
                Refresh();
            });
            DownloadPath = await downloader.DownloadAsync(selected, Kind, directory, progress, token);
            downloadedTag = selected.Release.Tag;
            Progress = 100;
            status = ReadyHint;
        });
    }

    internal void Cancel(bool checksOnly = false)
    {
        if (!checksOnly || !downloading) operation?.Cancel();
    }

    private async Task RunAsync(bool download, Func<CancellationToken, Task> run)
    {
        using var stop = new CancellationTokenSource();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        timeout.CancelAfter(download ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(15));
        operation = stop;
        downloading = download;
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
            downloading = false;
            Refresh();
        }
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new(string.Empty));
}
