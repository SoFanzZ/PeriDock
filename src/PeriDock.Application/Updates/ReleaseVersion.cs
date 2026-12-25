namespace PeriDock.Application.Updates;

public sealed record ReleaseAsset(string Name, string? Digest, long? Size);

public sealed record ReleaseInfo(string Tag, bool Prerelease, bool Draft)
{
    public IReadOnlyList<ReleaseAsset> Assets { get; init; } = [];
    public bool RequireChecksum { get; init; }
}

public enum VersionRelation { Current, NewerAvailable, LocalNewer }

public sealed record ReleaseMatch(ReleaseInfo Release, VersionRelation Relation);

public static class ReleaseSelector
{
    public static bool IsValidTag(string tag) => Parse(tag) != null;

    public static ReleaseMatch? Select(string current, IEnumerable<ReleaseInfo> releases)
    {
        ArgumentNullException.ThrowIfNull(releases);
        var local = Parse(current) ?? throw new ArgumentException("Invalid local version.", nameof(current));
        ReleaseInfo? latest = null;
        Parsed? highest = null;
        foreach (var release in releases)
        {
            if (release.Draft || Parse(release.Tag) is not { } candidate) continue;
            // Either the provider flag or the tag itself can identify a preview.
            if (!local.IsPreview && (release.Prerelease || candidate.IsPreview)) continue;
            if (highest != null && Compare(candidate, highest) <= 0) continue;
            latest = release;
            highest = candidate;
        }

        if (latest == null || highest == null) return null;
        return new(latest, Compare(highest, local) switch
        {
            > 0 => VersionRelation.NewerAvailable,
            < 0 => VersionRelation.LocalNewer,
            _ => VersionRelation.Current
        });
    }

    private sealed record Parsed(string[] Core, string[] Preview)
    {
        public bool IsPreview => Preview.Length > 0;
    }

    // Only accept short SemVer tags suitable for a single URL path segment.
    private static Parsed? Parse(string? tag)
    {
        if (tag is not { Length: > 0 and <= 128 }) return null;
        if (tag[0] is 'v' or 'V') tag = tag[1..];
        var parts = tag.Split('+', 2);
        if (parts.Length == 2 && !parts[1].Split('.').All(IsIdentifier)) return null;
        var version = parts[0].Split('-', 2);
        var core = version[0].Split('.');
        if (core.Length != 3 || !core.All(s => IsNumeric(s) && !HasLeadingZero(s))) return null;
        string[] preview = version.Length == 2 ? version[1].Split('.') : [];
        if (preview.Any(s => !IsIdentifier(s) || (IsNumeric(s) && HasLeadingZero(s)))) return null;
        return new(core, preview);
    }

    private static bool IsNumeric(string value) => value.Length > 0 && value.All(char.IsAsciiDigit);
    private static bool HasLeadingZero(string value) => value.Length > 1 && value[0] == '0';
    private static bool IsIdentifier(string value) =>
        value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static int Compare(Parsed left, Parsed right)
    {
        for (int i = 0; i < 3; i++)
        {
            int result = CompareDigits(left.Core[i], right.Core[i]);
            if (result != 0) return result;
        }
        if (left.IsPreview != right.IsPreview) return left.IsPreview ? -1 : 1;
        for (int i = 0; i < Math.Min(left.Preview.Length, right.Preview.Length); i++)
        {
            string a = left.Preview[i], b = right.Preview[i];
            bool numeric = IsNumeric(a);
            if (numeric != IsNumeric(b)) return numeric ? -1 : 1;
            int result = numeric ? CompareDigits(a, b) : string.CompareOrdinal(a, b);
            if (result != 0) return result;
        }
        return left.Preview.Length.CompareTo(right.Preview.Length);
    }

    // Leading zeros were rejected during parsing. Compare without any integer overflow.
    private static int CompareDigits(string a, string b) =>
        a.Length == b.Length ? string.CompareOrdinal(a, b) : a.Length.CompareTo(b.Length);
}
