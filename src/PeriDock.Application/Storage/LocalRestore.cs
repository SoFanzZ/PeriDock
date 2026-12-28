using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PeriDock.Core;

namespace PeriDock.Application.Storage;

public sealed record SavedGroup(string Label, IReadOnlyList<LinkKind> Modes);

// Local-only, explicitly reviewed settings replacement. This payload may only
// leave memory through the user + machine protected store, never JSON export.
public sealed class LocalRestore
{
    private sealed record Document(int Version, DateTimeOffset Created, Preferences Profile);
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        MaxDepth = 24, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ExcludeReadingPermissions } }
    };

    // Do not even carry placeholder grants in a restore point. Unmapped-member
    // rejection also prevents manually added fields from changing local consent.
    private static void ExcludeReadingPermissions(JsonTypeInfo type)
    {
        if (type.Type != typeof(Preferences)) return;
        foreach (var field in type.Properties.Where(p => p.Name is
            nameof(Preferences.AutomaticReading) or nameof(Preferences.ReadingChoices) or
            nameof(Preferences.AlternateRollback) or nameof(Preferences.BoundAlerts)).ToArray())
            type.Properties.Remove(field);
    }

    private readonly Document document;
    private readonly byte[] baseline;
    private readonly bool? priorRollback;

    private LocalRestore(Document saved, Preferences current)
    {
        document = saved;
        priorRollback = current.AlternateRollback;
        var before = Profile(current);
        baseline = Encode(before);
        ChangesProfile = !baseline.AsSpan().SequenceEqual(Encode(saved.Profile));
        Groups = Describe(saved.Profile);
        ReplacedGroups = Describe(before).Count;
    }

    public DateTimeOffset Created => document.Created;
    public bool ChangesProfile { get; }
    public int DeviceCount => document.Profile.Devices.Count;
    public int DriverLinks => document.Profile.Devices.Values.Count(x => x.DriverUrl != null);
    public int Paused => document.Profile.Devices.Values.Count(x => x.Paused);
    public ColorTheme Theme => document.Profile.Theme;
    public IReadOnlyList<SavedGroup> Groups { get; }
    public int ReplacedGroups { get; }

    private static List<SavedGroup> Describe(Preferences p)
    {
        var list = new List<SavedGroup>();
        foreach (var g in p.Groups.GroupBy(x => x.Value).Where(g => g.Count() > 1))
        {
            var members = g.Select(x =>
            {
                if (!ChannelKey.TryParse(x.Key, out var key)) throw new InvalidDataException();
                return (key.Link, Info: p.KnownConnections.GetValueOrDefault(x.Key));
            }).ToArray();
            string name = p.For(g.Key).Alias ?? members.Select(x => x.Info?.CableModel ?? x.Info?.ReceiverModel ?? x.Info?.NearLinkModel)
                .FirstOrDefault(x => x != null) ?? members.Select(x => x.Info?.DisplayName(x.Link))
                .FirstOrDefault(x => x != null) ?? $"设备组 {list.Count + 1}";
            list.Add(new(name, members.Select(x => x.Link).ToArray()));
        }
        return list;
    }

    // Exclude transport grants, addresses resolved from receiver slots, readings,
    // notification state, recording/adapter/online consent and update sources.
    private static Preferences Profile(Preferences p) => new()
    {
        Theme = p.Theme, Sort = p.Sort, Expansion = p.Expansion, Pinned = p.Pinned,
        TransparentTaskbar = p.TransparentTaskbar, Taskbar = p.Taskbar, Reminders = p.Reminders,
        PanelPositions = new(p.PanelPositions), Groups = new(p.Groups),
        PreviouslySeparate = new(p.PreviouslySeparate), KnownConnections = new(p.KnownConnections),
        Devices = p.Devices.ToDictionary(x => x.Key, x => x.Value with { QuietDischarge = null, SnoozeUntil = null })
    };

    private static byte[] Encode<T>(T item) => JsonSerializer.SerializeToUtf8Bytes(item, Format);

    public static byte[] Capture(Preferences source, DateTimeOffset now)
    {
        var value = Profile(source);
        if (!JsonSettings.Validate(value) || value.Groups.Keys.Any(k => !ChannelKey.TryParse(k, out _)))
            throw new InvalidDataException();
        // The protected profile itself is unchanged, including for older readers.
        var data = Encode(new Document(1, now, value with { Schema = 9 }));
        if (data.Length > MaxBytes) throw new InvalidDataException();
        return data;
    }

    public static LocalRestore Preview(byte[] data, Preferences current)
    {
        if (data.Length is 0 or > MaxBytes) throw new InvalidDataException();
        try
        {
            if (JsonSerializer.Deserialize<Document>(data, Format) is not
                { Version: 1, Profile: { } p } saved || saved.Created == default) throw new InvalidDataException();
            // v8 restore points predate reading choices and have the same allowlist.
            if (p.Schema is 8 or 9) p = p with { Schema = Preferences.CurrentSchema };
            if (!JsonSettings.Validate(p)
                || p.Groups.Keys.Any(k => !ChannelKey.TryParse(k, out _)) ||
                !Encode(p).AsSpan().SequenceEqual(Encode(Profile(p)))) throw new InvalidDataException();
            return new(saved with { Profile = p }, current);
        }
        catch (JsonException e) { throw new InvalidDataException(null, e); }
    }

    internal Preferences? Apply(Preferences current)
    {
        if (priorRollback != current.AlternateRollback || !baseline.AsSpan().SequenceEqual(Encode(Profile(current)))) return null;
        var saved = Profile(document.Profile);
        var result = current.Copy() with
        {
            Theme = saved.Theme, Sort = saved.Sort, Expansion = saved.Expansion, Pinned = saved.Pinned,
            TransparentTaskbar = saved.TransparentTaskbar, Taskbar = saved.Taskbar, Reminders = saved.Reminders,
            PanelPositions = saved.PanelPositions, Devices = saved.Devices, Groups = saved.Groups,
            PreviouslySeparate = saved.PreviouslySeparate, KnownConnections = saved.KnownConnections
        };
        BindingAlerts.RestoreMembership(result, current);
        DeviceOrder.RepairDuplicates(result);
        return result;
    }
}
