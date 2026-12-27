using System.Diagnostics;

namespace PeriDock.Windows.Shell;

// These targets are fixed by the product, never supplied by a device or loaded from settings.
public static class ProductLinks
{
    internal const string Releases = Application.Updates.GitHubReleaseSource.Releases;
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeriDock");

    internal static string GuidePath(string installation) => Path.Combine(installation, "guide.html");
    internal static string CompatibilityPath(string installation) => Path.Combine(installation, "compatibility.html");

    public static void OpenReleases() => Open(Releases);

    public static bool OpenGuide() => OpenBundled(GuidePath(AppContext.BaseDirectory));
    public static bool OpenCompatibilityGuide() => OpenBundled(CompatibilityPath(AppContext.BaseDirectory));

    private static bool OpenBundled(string guide)
    {
        if (!File.Exists(guide)) return false;
        Open(guide);
        return true;
    }

    public static bool OpenDataFolder()
    {
        if (!Directory.Exists(DataFolder)) return false;
        Open(DataFolder);
        return true;
    }

    private static void Open(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }
}
