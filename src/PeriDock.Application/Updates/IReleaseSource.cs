namespace PeriDock.Application.Updates;

// Each provider owns its public feed, project URLs and permitted asset redirect hosts.
public interface IReleaseSource
{
    string Name { get; }
    Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken);
    Uri GetPage(string? tag);
    Uri GetDownload(string tag, string name);
    bool IsAssetHost(Uri uri);
}
