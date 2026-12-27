using System.Diagnostics;
using System.IO;
using System.Net.Http;
using PeriDock.Application.Updates;

namespace PeriDock.Desktop;

public partial class App
{
    // No timer, credentials, cookies or follow-up request to an unvalidated redirect.
    private readonly HttpClient updateHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(6),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private ReleaseSources? releaseSources;
    // Opt in at build time only after the mirror's ownership, assets, digest
    // checks and download hosts have been verified against a live release.
    private ReleaseSources Sources => releaseSources ??= new ReleaseSources(updateHttp, mirrorAvailable: false);
    private IReleaseSource Releases => Sources.Select(model.Updates.UseMirror);

    private void SwitchSource()
    {
        if (!Sources.MirrorAvailable || model.Updates.Busy) return;
        model.Updates.SelectSource(Sources.Select(!model.Updates.UseMirror));
        monitor.DesktopSettings.SetUpdateSource(model.Updates.UseMirror);
    }

    internal static PackageKind IdentifyPackage(string directory)
    {
        string install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "PeriDock", "app");
        if (IsInstallerDirectory(directory, install) && File.Exists(Path.Combine(install, "Uninstall.exe")))
            return PackageKind.Installer;
        return File.Exists(Path.Combine(directory, "coreclr.dll")) ? PackageKind.Portable : PackageKind.FrameworkDependent;
    }

    internal static bool IsInstallerDirectory(string directory, string install)
    {
        string path = Path.TrimEndingDirectorySeparator(directory);
        return path.Equals(install, StringComparison.OrdinalIgnoreCase) ||
            path.Equals(Path.Combine(install, "runtime"), StringComparison.OrdinalIgnoreCase);
    }

    private void ShowRelease()
    {
        var page = Releases.GetPage(model.Updates.Tag);
        if (page.Scheme != Uri.UriSchemeHttps) return;
        using var process = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
    }

    private async Task<bool> ShowUpdateFolderAsync()
    {
        if (!await model.Updates.VerifyReadyAsync() || stopping) return false;
        var path = model.Updates.DownloadPath;
        if (!model.Updates.Ready || !File.Exists(path) || Path.GetDirectoryName(path) is not { } folder)
        {
            model.Message("找不到更新包，请重新检查更新。");
            return false;
        }
        using var process = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        return true;
    }
}
