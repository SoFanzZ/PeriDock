using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PeriDock.Core;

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
        Converters = { new NamedOptionConverter<ColorTheme>(), new NamedOptionConverter<ListOrder>(),
            new NamedOptionConverter<TaskbarStyle>(), new NamedOptionConverter<TaskbarDensity>(),
            new NamedOptionConverter<DeviceIcon>() }
    };

    private sealed record Item(string Key, string? Alias, int Order, bool Hidden, bool Muted,
        int Low, int Critical, int ChargeTarget, bool ShowOnTaskbar, int? TaskbarColor, int? TaskbarRank,
        PanelPositions? Positions, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeviceIcon? Icon = null)
    {
        internal DeviceSettings Apply(DeviceSettings current, bool aliases) => current with
        {
            Alias = aliases ? Alias : current.Alias, Order = Order, Hidden = Hidden, Muted = Muted,
            Low = Low, Critical = Critical, ChargeTarget = ChargeTarget, ShowOnTaskbar = ShowOnTaskbar,
            TaskbarColor = TaskbarColor, TaskbarRank = TaskbarRank, Icon = Icon ?? current.Icon
        };
    }

    private sealed record Archive(int Version, ColorTheme Theme, ListOrder Sort, bool Transparent,
        TaskbarPreferences Taskbar, bool IncludesAliases, string? Pinned, Item[] Devices,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReminderTemplate? Reminders = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Inherited = null);

    private readonly Archive archive;
    private SettingsBackup(Archive archive) => this.archive = archive;

    private static string Key(string id) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"PeriDock/backup/v1/{id}")))[..32];

    // An offline slot is not proof that its old child is still paired. Never
    // guess a match by vendor, model, alias or the receiver's shared bus alone.
    private static bool StillBound(Preferences settings, ChannelKey key) =>
        key.Slot == null || key.Child != null &&
        settings.Bindings.GetValueOrDefault((key with { Child = null }).Id) == key.Child;

    private static IEnumerable<string> StableConnections(Preferences settings)
    {
        foreach (var id in settings.KnownConnections.Keys)
        {
            if (!ChannelKey.TryParse(id, out var key) || !StillBound(settings, key)) continue;
            if (settings.Groups.GetValueOrDefault(id, id) == id) yield return id;
        }
    }

    public static string Export(Preferences settings, bool includeAliases = false, bool? includeReminders = null)
    {
        // A v1 archive has no icon field and leaves existing icon choices untouched.
        bool icons = settings.Devices.Values.Any(d => d.Icon != DeviceIcon.Automatic);
        var entries = settings.Devices.Keys.Concat(settings.PanelPositions.Keys)
            .Distinct(StringComparer.Ordinal).Select(id =>
            {
                var d = settings.For(id);
                return new Item(Key(id), includeAliases ? d.Alias : null, d.Order, d.Hidden, d.Muted, d.Low,
                    d.Critical, d.ChargeTarget, d.ShowOnTaskbar, d.TaskbarColor, d.TaskbarRank,
                    settings.PanelPositions.GetValueOrDefault(id), icons ? d.Icon : null);
            }).OrderBy(d => d.Key, StringComparer.Ordinal).ToArray();
        var template = (includeReminders ?? settings.Reminders != ReminderTemplate.Standard) ? settings.Reminders : null;
        // Uncustomized devices inherit only the thresholds. Do not export a
        // synthetic default item that would clear an unrelated local alias or mute.
        var inherited = template == null ? null : StableConnections(settings)
            .Where(id => !settings.Devices.ContainsKey(id) && !settings.PanelPositions.ContainsKey(id))
            .Select(Key).Order(StringComparer.Ordinal).ToArray();
        var result = new Archive(template != null ? 3 : icons ? 2 : 1, settings.Theme, settings.Sort,
            settings.TransparentTaskbar, settings.Taskbar, includeAliases, settings.Pinned == null ? null : Key(settings.Pinned),
            entries, template, inherited);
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
        if (archive.Version is not (1 or 2 or 3) || !Enum.IsDefined(archive.Sort) || !Enum.IsDefined(archive.Theme) ||
            (archive.Version == 3) != (archive.Reminders != null) || (archive.Version == 3) != (archive.Inherited != null) ||
            archive.Reminders is { IsValid: false } || archive.Inherited is { Length: > Preferences.DeviceLimit } ||
            archive.Taskbar is not { IsValid: true } || archive.Devices is not { Length: <= 1000 } ||
            archive.Pinned != null && !ValidKey(archive.Pinned)) throw new InvalidDataException();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var digest in archive.Inherited ?? [])
            if (!ValidKey(digest) || !seen.Add(digest)) throw new InvalidDataException();
        bool icons = archive.Version == 2 || archive.Version == 3 && archive.Devices.FirstOrDefault()?.Icon != null;
        foreach (var item in archive.Devices)
        {
            if (item == null || !ValidKey(item.Key) || !seen.Add(item.Key) || item.Positions is { IsValid: false } ||
                icons != item.Icon.HasValue ||
                !archive.IncludesAliases && item.Alias != null || !item.Apply(new(), true).IsValid)
                throw new InvalidDataException();
        }
        return new(archive);
    }

    public SettingsRestore Preview(Preferences current, IEnumerable<string> deviceIds)
    {
        var active = deviceIds.ToArray();
        var known = current.Devices.Keys.Concat(current.PanelPositions.Keys)
            .Concat(current.Groups.Values).Concat(current.Groups.Keys).Concat(current.Last.Keys);
        if (current.Pinned != null) known = known.Append(current.Pinned);
        var local = known.Where(id => !ChannelKey.TryParse(id, out var key) || StillBound(current, key))
            .Concat(StableConnections(current)).Concat(active)
            .Distinct(StringComparer.Ordinal)
            .Select(id => (Id: id, Owner: current.Groups.GetValueOrDefault(id, id)))
            // Reject ambiguous chains instead of using an intermediate, invisible group.
            .Where(x => current.Groups.GetValueOrDefault(x.Owner, x.Owner) == x.Owner)
            .ToDictionary(x => Key(x.Id), x => x.Owner, StringComparer.Ordinal);
        string? pinned = archive.Pinned == null ? null : local.GetValueOrDefault(archive.Pinned);
        bool pinSkipped = archive.Pinned != null && pinned == null;
        var entries = archive.Devices.Select(d => d.Key).Concat(archive.Inherited ?? []).ToArray();
        // Several previous cards can now be a single device. Prefer the group's
        // own entry. Never let the accidental export order decide which settings win.
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        bool grouped = false;
        foreach (var match in entries.Where(local.ContainsKey).GroupBy(digest => local[digest], StringComparer.Ordinal))
        {
            if (match.Count() == 1) targets.Add(match.First(), match.Key);
            else
            {
                grouped = true;
                string primary = Key(match.Key);
                if (match.Contains(primary)) targets.Add(primary, match.Key);
            }
        }
        var candidate = current.Copy() with
        {
            Theme = archive.Theme, Sort = archive.Sort, Taskbar = archive.Taskbar,
            TransparentTaskbar = archive.Transparent, Reminders = archive.Reminders ?? current.Reminders,
            Pinned = pinSkipped ? current.Pinned : pinned
        };
        if (candidate.Reminders != current.Reminders)
        {
            // As for a manual template change, protect existing local devices
            // that were not part of the backup from the new-device defaults.
            foreach (var id in current.ImplicitDevices(active))
                candidate.Devices[id] = current.Reminders.Options;
        }
        foreach (var digest in archive.Inherited ?? [])
        {
            if (!targets.TryGetValue(digest, out var id)) continue;
            var original = current.For(id);
            var restored = original with { Low = candidate.Reminders.Low, Critical = candidate.Reminders.Critical };
            if (current.Devices.ContainsKey(id)) candidate.Devices[id] = restored;
            else candidate.Devices.Remove(id);
        }
        foreach (var item in archive.Devices)
        {
            if (!targets.TryGetValue(item.Key, out var id)) continue;
            var original = current.For(id);
            var restored = item.Apply(original, archive.IncludesAliases);
            if (restored != candidate.For(id)) candidate.Devices[id] = restored;
            if (item.Positions == null) candidate.PanelPositions.Remove(id);
            else candidate.PanelPositions[id] = item.Positions;
        }
        var affected = targets.Values.ToHashSet(StringComparer.Ordinal);
        bool reveal = false;
        if (pinned != null)
        {
            affected.Add(pinned);
            reveal = candidate.For(pinned).Hidden || current.For(pinned).Hidden;
            if (candidate.For(pinned).Hidden)
                candidate.Devices[pinned] = candidate.For(pinned) with { Hidden = false };
        }
        else if (candidate.Pinned is { } previous && candidate.For(previous).Hidden)
            candidate = candidate with { Pinned = null };
        if (candidate.Pinned == null && current.Pinned != null) affected.Add(current.Pinned);
        if (candidate.Devices.Count > Preferences.DeviceLimit || candidate.PanelPositions.Count > PanelPositions.Limit)
            throw new InvalidDataException();
        DeviceOrder.RepairDuplicates(candidate, affected);
        int changed = affected.Count(id => candidate.For(id) != current.For(id) ||
            current.PanelPositions.GetValueOrDefault(id) != candidate.PanelPositions.GetValueOrDefault(id) ||
            candidate.Pinned != current.Pinned && id == (candidate.Pinned ?? current.Pinned));
        int missed = entries.Length - targets.Count +
            (pinSkipped && !entries.Contains(archive.Pinned) ? 1 : 0);
        return new(current.Copy(), candidate, affected.Count, changed, missed, archive.IncludesAliases,
            affected.Count(id => candidate.For(id).Hidden), affected.Count(id => candidate.For(id).Muted), archive.Reminders)
        {
            RevealPinned = reveal, PinSkipped = pinSkipped, GroupedConflicts = grouped,
            PinChanged = candidate.Pinned != current.Pinned, PinCleared = candidate.Pinned == null && current.Pinned != null
        };
    }
}

public sealed class SettingsRestore
{
    private readonly Preferences before, candidate;
    internal SettingsRestore(Preferences before, Preferences candidate, int matched, int changed, int skipped,
        bool aliases, int hidden, int muted, ReminderTemplate? reminders)
    {
        this.before = before;
        this.candidate = candidate;
        Matched = matched;
        Changed = changed;
        Skipped = skipped;
        IncludesAliases = aliases;
        Muted = muted;
        Hidden = hidden;
        Reminders = reminders;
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
    public bool RevealPinned { get; internal init; }
    public bool PinSkipped { get; internal init; }
    public bool GroupedConflicts { get; internal init; }
    public bool PinChanged { get; internal init; }
    public bool PinCleared { get; internal init; }
    public ReminderTemplate? Reminders { get; }

    // Apply only the exact subset the user previewed. Preserve telemetry and
    // alerts that may have arrived while the preview was visible.
    internal Preferences? Merge(Preferences live)
    {
        static bool Same<T>(Dictionary<string, T> a, Dictionary<string, T> b) =>
            a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var val) &&
                EqualityComparer<T>.Default.Equals(p.Value, val));
        if (live.Theme != before.Theme || live.Sort != before.Sort || live.Taskbar != before.Taskbar ||
            live.TransparentTaskbar != before.TransparentTaskbar || live.Pinned != before.Pinned ||
            live.Reminders != before.Reminders || !Same(live.Bindings, before.Bindings) ||
            !Same(live.KnownConnections, before.KnownConnections) ||
            !Same(live.Devices, before.Devices) || !Same(live.Groups, before.Groups) ||
            !Same(live.PanelPositions, before.PanelPositions)) return null;
        return live with
        {
            Theme = candidate.Theme, Sort = candidate.Sort, TransparentTaskbar = candidate.TransparentTaskbar,
            Taskbar = candidate.Taskbar, Pinned = candidate.Pinned, Reminders = candidate.Reminders,
            Devices = new(candidate.Devices), PanelPositions = new(candidate.PanelPositions)
        };
    }
}
