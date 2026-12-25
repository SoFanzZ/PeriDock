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
    private IReleaseSource? releaseSource;
    private IReleaseSource Releases => releaseSource ??= new GitHubReleaseSource(updateHttp);

    internal static PackageKind IdentifyPackage(string directory)
    {
        string install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "PeriDock", "app");
        if (string.Equals(Path.TrimEndingDirectorySeparator(directory), install, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.Combine(directory, "Uninstall.exe"))) return PackageKind.Installer;
        return File.Exists(Path.Combine(directory, "coreclr.dll")) ? PackageKind.Portable : PackageKind.FrameworkDependent;
    }

    private void ShowRelease()
    {
        var page = Releases.GetPage(model.Updates.Tag);
        if (page.Scheme != Uri.UriSchemeHttps) return;
        using var process = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
    }

    private bool ShowUpdateFolder()
    {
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
