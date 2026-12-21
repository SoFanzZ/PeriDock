using PeriDock.Core;

namespace PeriDock.Application;

public enum ListOrder { Battery, Custom }

public sealed record DeviceSettings(string? Alias = null, int Order = 100, bool Hidden = false, bool Paused = false,
    bool Muted = false, int Low = 20, int Critical = 10, DateTimeOffset? SnoozeUntil = null)
{
    public bool IsValid => Critical >= 0 && Low > Critical && Low <= 95 && Order is >= 0 and <= 9999
        && (Alias is null || (Alias.Length <= 60 && !Alias.Any(char.IsControl)));
}

public sealed record Preferences
{
    public const int CurrentSchema = 2;
    public int Schema { get; init; } = CurrentSchema;
    public ListOrder Sort { get; init; }
    public string? Pinned { get; init; }
    public Dictionary<string, DeviceSettings> Devices { get; init; } = [];
    public Dictionary<string, string> Groups { get; init; } = [];
    public Dictionary<string, string> Bindings { get; init; } = [];
    public Dictionary<string, int> OfflineLevels { get; init; } = [];
    public Dictionary<string, AlertSeverity> Alerts { get; init; } = [];
    public Dictionary<string, IReadOnlyList<RecordedCell>> Last { get; init; } = [];
    public bool HistoryEnabled { get; init; }
    public int HistoryDays { get; init; } = 7;
    public DeviceSettings For(string deviceId) => Devices.GetValueOrDefault(deviceId) ?? new();

    public Preferences Copy() => this with
    {
        Devices = new(Devices), Groups = new(Groups), Bindings = new(Bindings), OfflineLevels = new(OfflineLevels),
        Alerts = new(Alerts), Last = new(Last)
    };
}

public sealed record DeviceCard(string Id, string Title, DeviceSettings Options, ChannelView Active,
    IReadOnlyList<ChannelView> Channels, bool Pinned)
{
    public int? Percent => Active.Percent;
    public bool Paused => Options.Paused || Active.Paused;
    public bool IsLow => Percent <= Options.Low;
    public bool IsCritical => Percent <= Options.Critical;
    public Endpoint Device => Active.Device;
}

public static class DeviceLayout
{
    // Only protocol-confirmed identity may join distinct transports automatically.
    public static string GroupOf(Endpoint endpoint, Preferences settings) =>
        settings.Groups.GetValueOrDefault(endpoint.Id) ?? DefaultGroup(endpoint);

    private static string DefaultGroup(Endpoint endpoint) =>
        endpoint.ConfirmedIdentity is { Length: > 0 } identity ? "confirmed-" + identity : endpoint.Id;

    public static IReadOnlyList<DeviceCard> Cards(IEnumerable<ChannelView> channels, Preferences settings)
    {
        var cards = channels.GroupBy(c => GroupOf(c.Device, settings)).Select(group =>
        {
            var options = settings.For(group.Key);
            var ordered = group.OrderByDescending(x => x.Current.Count > 0)
                .ThenByDescending(x => !x.Paused && x.State == LinkState.Online)
                .ThenByDescending(x => x.Current.Any(c => c.Value.SampledAt.HasValue))
                .ThenByDescending(x => x.LastSuccess)
                .ThenBy(x => x.Device.Id, StringComparer.Ordinal).ToArray();
            var active = ordered[0];
            return new DeviceCard(group.Key, string.IsNullOrWhiteSpace(options.Alias) ? active.Device.Label ?? active.Device.Name : options.Alias,
                options, active, ordered, settings.Pinned == group.Key);
        });
        return (settings.Sort == ListOrder.Custom
            ? cards.OrderBy(x => x.Options.Order)
            : cards.OrderBy(x => x.Percent ?? int.MaxValue))
            .ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
    }

    public static DeviceCard? TrayCard(IReadOnlyList<DeviceCard> cards)
    {
        var visible = cards.Where(x => !x.Options.Hidden).ToList();
        return visible.FirstOrDefault(x => x.Pinned) ??
            visible.Where(x => x.Percent.HasValue).MinBy(x => x.Percent) ??
            visible.FirstOrDefault(x => x.Active.Current.Count > 0);
    }

    public static void Merge(Preferences settings, DeviceCard primary, DeviceCard secondary)
    {
        if (primary.Id == secondary.Id) return;
        foreach (var channel in primary.Channels.Concat(secondary.Channels))
            settings.Groups[channel.Device.Id] = primary.Id;
        foreach (var id in settings.Groups.Where(x => x.Value == secondary.Id).Select(x => x.Key).ToArray())
            settings.Groups[id] = primary.Id;
    }

    public static void Split(Preferences settings, DeviceCard card)
    {
        foreach (var id in settings.Groups.Where(x => x.Value == card.Id).Select(x => x.Key).ToArray())
            settings.Groups[id] = id;

        // Keep one channel under a protocol-confirmed key so that its pin, alias and alert state survive.
        // Previously independent channels keep their own preferences when a manual merge is undone.
        bool retained = false;
        foreach (var channel in card.Channels)
        {
            var device = channel.Device;
            var original = DefaultGroup(device);
            if (original != device.Id && original == card.Id && !retained)
            {
                settings.Groups.Remove(device.Id);
                retained = true;
                continue;
            }
            settings.Groups[device.Id] = device.Id;
            if (original != device.Id && settings.Devices.TryGetValue(original, out var inherited))
                settings.Devices.TryAdd(device.Id, inherited with { Alias = null });
        }
    }
}
