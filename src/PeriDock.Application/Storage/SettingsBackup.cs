using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PeriDock.Application.Storage;

// This is a separate, allow-listed interchange format. Loading a backup cannot
// enable polling, open a URI, change startup, upload anything or inject readings.
public sealed class SettingsBackup
{
    private const int Limit = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, MaxDepth = 8,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private sealed record Item(string Key, string? Alias, int Order, bool Hidden, bool Muted,
        int Low, int Critical, int ChargeTarget, bool ShowOnTaskbar, int? TaskbarColor, int? TaskbarRank,
        PanelPositions? Positions)
    {
        internal DeviceSettings Apply(DeviceSettings current, bool aliases) => current with
        {
            Alias = aliases ? Alias : current.Alias, Order = Order, Hidden = Hidden, Muted = Muted,
            Low = Low, Critical = Critical, ChargeTarget = ChargeTarget, ShowOnTaskbar = ShowOnTaskbar,
            TaskbarColor = TaskbarColor, TaskbarRank = TaskbarRank
        };
    }

    private sealed record Archive(int Version, ColorTheme Theme, ListOrder Sort, bool Transparent,
        TaskbarPreferences Taskbar, bool IncludesAliases, string? Pinned, Item[] Devices);

    private readonly Archive archive;
    private SettingsBackup(Archive archive) => this.archive = archive;

    private static string Key(string id) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"PeriDock/backup/v1/{id}")))[..32];

    public static string Export(Preferences settings, bool includeAliases = false)
    {
        var entries = settings.Devices.Keys.Concat(settings.PanelPositions.Keys)
            .Distinct(StringComparer.Ordinal).Select(id =>
            {
                var d = settings.For(id);
                return new Item(Key(id), includeAliases ? d.Alias : null, d.Order, d.Hidden, d.Muted, d.Low,
                    d.Critical, d.ChargeTarget, d.ShowOnTaskbar, d.TaskbarColor, d.TaskbarRank,
                    settings.PanelPositions.GetValueOrDefault(id));
            }).OrderBy(d => d.Key, StringComparer.Ordinal).ToArray();
        var result = new Archive(1, settings.Theme, settings.Sort, settings.TransparentTaskbar, settings.Taskbar,
            includeAliases, settings.Pinned == null ? null : Key(settings.Pinned), entries);
        var text = JsonSerializer.Serialize(result, Format);
        if (Encoding.UTF8.GetByteCount(text) > Limit) throw new InvalidDataException();
        return text;
    }

    public static async Task<SettingsBackup> ReadAsync(string path, CancellationToken token = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is <= 0 or > Limit) throw new InvalidDataException();
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return Parse(bytes);
    }

    public static SettingsBackup Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length is 0 or > Limit) throw new InvalidDataException();
        Archive archive;
        try { archive = JsonSerializer.Deserialize<Archive>(data, Format) ?? throw new InvalidDataException(); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid settings backup.", ex); }
        static bool ValidKey(string? value) => value is { Length: 32 } && value.All(char.IsAsciiHexDigitUpper);
        if (archive.Version != 1 || !Enum.IsDefined(archive.Sort) || !Enum.IsDefined(archive.Theme) ||
            archive.Taskbar is not { IsValid: true } || archive.Devices is not { Length: <= 1000 } ||
            archive.Pinned != null && !ValidKey(archive.Pinned)) throw new InvalidDataException();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in archive.Devices)
        {
            if (item == null || !ValidKey(item.Key) || !seen.Add(item.Key) || item.Positions is { IsValid: false } ||
                !archive.IncludesAliases && item.Alias != null || !item.Apply(new(), true).IsValid)
                throw new InvalidDataException();
        }
        return new(archive);
    }

    public SettingsRestore Preview(Preferences current, IEnumerable<string> deviceIds)
    {
        var known = deviceIds.Concat(current.Devices.Keys).Concat(current.PanelPositions.Keys)
            .Concat(current.Groups.Values).Concat(current.Last.Keys);
        if (current.Pinned != null) known = known.Append(current.Pinned);
        var local = known.Distinct(StringComparer.Ordinal).ToDictionary(Key, StringComparer.Ordinal);
        var candidate = current.Copy() with
        {
            Theme = archive.Theme, Sort = archive.Sort, Taskbar = archive.Taskbar,
            TransparentTaskbar = archive.Transparent,
            Pinned = archive.Pinned == null ? null : local.GetValueOrDefault(archive.Pinned) ?? current.Pinned
        };
        int matched = 0, changed = 0, muted = 0, hidden = 0;
        foreach (var item in archive.Devices)
        {
            if (!local.TryGetValue(item.Key, out var id)) continue;
            var original = current.For(id);
            var restored = item.Apply(original, archive.IncludesAliases);
            if (restored != original || current.PanelPositions.GetValueOrDefault(id) != item.Positions) changed++;
            if (restored.Hidden) hidden++;
            if (restored.Muted) muted++;
            if (restored != original) candidate.Devices[id] = restored;
            if (item.Positions == null) candidate.PanelPositions.Remove(id);
            else candidate.PanelPositions[id] = item.Positions;
            matched++;
        }
        if (candidate.Devices.Count > 500 || candidate.PanelPositions.Count > PanelPositions.Limit)
            throw new InvalidDataException();
        return new(current.Copy(), candidate, matched, changed, archive.Devices.Length - matched,
            archive.IncludesAliases, hidden, muted);
    }
}

public sealed class SettingsRestore
{
    private readonly Preferences before, candidate;
    internal SettingsRestore(Preferences before, Preferences candidate, int matched, int changed, int skipped,
        bool aliases, int hidden, int muted)
    {
        this.before = before;
        this.candidate = candidate;
        Matched = matched;
        Changed = changed;
        Skipped = skipped;
        IncludesAliases = aliases;
        Muted = muted;
        Hidden = hidden;
    }

    public ColorTheme Theme => candidate.Theme;
    public ListOrder Sort => candidate.Sort;
    public bool Transparent => candidate.TransparentTaskbar;
    public bool IncludesAliases { get; }
    public int Matched { get; }
    public int Changed { get; }
    public int Skipped { get; }
    public int Muted { get; }
    public int Hidden { get; }

    // Apply only the exact subset the user previewed. Preserve telemetry and
    // alerts that may have arrived while the preview was visible.
    internal Preferences? Merge(Preferences live)
    {
        static bool Same<T>(Dictionary<string, T> a, Dictionary<string, T> b) =>
            a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var val) &&
                EqualityComparer<T>.Default.Equals(p.Value, val));
        if (live.Theme != before.Theme || live.Sort != before.Sort || live.Taskbar != before.Taskbar ||
            live.TransparentTaskbar != before.TransparentTaskbar || live.Pinned != before.Pinned ||
            !Same(live.Devices, before.Devices) || !Same(live.Groups, before.Groups) ||
            !Same(live.PanelPositions, before.PanelPositions)) return null;
        return live with
        {
            Theme = candidate.Theme, Sort = candidate.Sort, TransparentTaskbar = candidate.TransparentTaskbar,
            Taskbar = candidate.Taskbar, Pinned = candidate.Pinned,
            Devices = new(candidate.Devices), PanelPositions = new(candidate.PanelPositions)
        };
    }
}
