using PeriDock.Core;

namespace PeriDock.Application;

public enum ListOrder { Battery, Custom }
public enum ColorTheme { Jade, Graphite, Iris, Chestnut, Ocean, Rose }

public sealed record DeviceSettings(string? Alias = null, int Order = 100, bool Hidden = false, bool Paused = false,
    bool Muted = false, int Low = 20, int Critical = 10, DateTimeOffset? SnoozeUntil = null, string? DriverUrl = null,
    bool ShowOnTaskbar = false, int? TaskbarColor = null, int ChargeTarget = 0, int? TaskbarRank = null)
{
    // Store opaque RGB independently of the desktop UI. Null follows the current taskbar style.
    internal static bool ValidTaskbarColor(int? rgb) => rgb is null or (>= 0 and <= 0xFFFFFF);

    public DeviceSettings WithAlias(string? name) =>
        this with { Alias = string.IsNullOrWhiteSpace(name) ? null : name.Trim() };

    public bool IsValid => Critical >= 0 && Low > Critical && Low <= 95 && Order is >= 0 and <= 9999
        && TaskbarRank is null or (>= 0 and < 500)
        && ValidTaskbarColor(TaskbarColor) && ChargeTarget is 0 or 80 or 90 or 100
        && (Alias is null || (Alias.Length <= 60 && !Alias.Any(char.IsControl)))
        && (DriverUrl is null || DriverAddress.TryParse(DriverUrl, out _));
}

public sealed record Preferences
{
    public const int CurrentSchema = 4;
    public int Schema { get; init; } = CurrentSchema;
    public ListOrder Sort { get; init; }
    public ColorTheme Theme { get; init; }
    public bool TransparentTaskbar { get; init; } = true;
    public TaskbarPreferences Taskbar { get; init; } = new();
    public bool CheckUpdatesOnStartup { get; init; } = true;
    public bool PreferGitee { get; init; }
    public string? Pinned { get; init; }
    public Dictionary<string, DeviceSettings> Devices { get; init; } = [];
    public Dictionary<string, PanelPositions> PanelPositions { get; init; } = [];
    public Dictionary<string, string> Groups { get; init; } = [];
    public HashSet<string> PreviouslySeparate { get; init; } = [];
    public Dictionary<string, string> Bindings { get; init; } = [];
    public Dictionary<string, int> OfflineLevels { get; init; } = [];
    public Dictionary<string, AlertSeverity> Alerts { get; init; } = [];
    public Dictionary<string, IReadOnlyList<RecordedCell>> Last { get; init; } = [];
    public bool HistoryEnabled { get; init; }
    public bool HistoryPaused { get; init; }
    public int HistoryDays { get; init; } = BatteryHistory.DefaultDays;
    public DeviceSettings For(string deviceId) => Devices.GetValueOrDefault(deviceId) ?? new();

    public Preferences Copy() => this with
    {
        Devices = new(Devices), PanelPositions = new(PanelPositions),
        Groups = new(Groups), PreviouslySeparate = new(PreviouslySeparate),
        Bindings = new(Bindings), OfflineLevels = new(OfflineLevels),
        Alerts = new(Alerts), Last = new(Last)
    };
}

public sealed record DeviceCard(string Id, string Title, DeviceSettings Options, ChannelView Active,
    IReadOnlyList<ChannelView> Channels, bool Pinned)
{
    // Persisted manual associations survive a restart even if only one channel is discoverable.
    public int UndiscoveredChannels { get; init; }
    public Cell? NoticeBattery { get; init; }
    public AlertSeverity LastNotice { get; init; }
    public bool CanSplit => Channels.Count + UndiscoveredChannels > 1;
    public bool Online => !Paused && Active.State == LinkState.Online && Active.Error != Failure.Disconnected;
    public int? Percent => Online ? Active.Percent : null;
    public bool Paused => Options.Paused || Active.Paused;
    public bool UnnamedUsb => Device.Link == LinkKind.Usb && Device.Kind == DeviceKind.Other && Options.Alias == null;
    public PanelGroup PanelGroup => Options.Hidden || Active.Error == Failure.Unsupported || UnnamedUsb
        ? PanelGroup.Hidden : Online ? PanelGroup.Connected : PanelGroup.Disconnected;
    internal PanelPositions? Positions { get; init; }
    public int? PanelRank => Positions?.For(PanelGroup);
    // The notification icon and the taskbar must use the same fresh cell for both charge and level.
    public Cell? ConfirmedBattery => !Online || Active.BusReleased || Active.Error != Failure.None ? null :
        Active.Current.Where(c => c.EvidenceAt.HasValue && c.Value is { Percent: not null, IsValid: true })
            .MinBy(c => c.Value.Percent)?.Value;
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
        var saved = settings.Groups.Count == 0 ? null :
            settings.Groups.Values.CountBy(id => id, StringComparer.Ordinal).ToDictionary();
        var cards = channels.GroupBy(c => GroupOf(c.Device, settings)).Select(group =>
        {
            var options = settings.For(group.Key);
            var ordered = group.OrderByDescending(x => x.Current.Count > 0)
                .ThenByDescending(x => !x.Paused && x.State == LinkState.Online)
                .ThenByDescending(x => x.Current.Any(c => c.Value.SampledAt.HasValue))
                .ThenByDescending(x => x.LastSuccess)
                .ThenBy(x => x.Device.Id, StringComparer.Ordinal).ToArray();
            var active = ordered[0];
            var notice = Alerts.ForExplanation(active, options);
            return new DeviceCard(group.Key, string.IsNullOrWhiteSpace(options.Alias) ? active.Device.Label ?? active.Device.Name : options.Alias,
                options, active, ordered, settings.Pinned == group.Key)
            {
                NoticeBattery = notice,
                LastNotice = notice != null
                    ? settings.Alerts.GetValueOrDefault(group.Key + "/" + notice.Part) : AlertSeverity.None,
                Positions = settings.PanelPositions.GetValueOrDefault(group.Key),
                UndiscoveredChannels = saved is null ? 0 : Math.Max(0,
                    saved.GetValueOrDefault(group.Key) - ordered.Count(c => settings.Groups.ContainsKey(c.Device.Id)))
            };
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
            visible.FirstOrDefault(x => x.Online && x.Active.Current.Count > 0);
    }

    public static void Merge(Preferences settings, DeviceCard primary, DeviceCard secondary)
    {
        if (primary.Id == secondary.Id) return;
        foreach (var channel in primary.Channels.Concat(secondary.Channels))
        {
            var id = channel.Device.Id;
            // Remember an explicit opt-out from protocol grouping even if it has no custom settings.
            if (DefaultGroup(channel.Device) != id && settings.Groups.GetValueOrDefault(id) == id)
                settings.PreviouslySeparate.Add(id);
            settings.Groups[id] = primary.Id;
        }
        foreach (var id in settings.Groups.Where(x => x.Value == secondary.Id).Select(x => x.Key).ToArray())
            settings.Groups[id] = primary.Id;
    }

    public static void Split(Preferences settings, DeviceCard card)
    {
        // Undo manual links even for channels not seen since restart. An independent channel
        // keeps its own configuration. Otherwise defer to its identity on rediscovery.
        foreach (var id in settings.Groups.Where(x => x.Value == card.Id).Select(x => x.Key).ToArray())
        {
            if (settings.PreviouslySeparate.Remove(id)) settings.Groups[id] = id;
            else settings.Groups.Remove(id);
        }

        // Retain one owner of each confirmed identity, including an unrelated group that was
        // manually linked by mistake. Additional channels get separate, conservative settings.
        var retained = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in card.Channels)
        {
            var device = channel.Device;
            var original = DefaultGroup(device);
            if (settings.Groups.ContainsKey(device.Id)) continue;
            if (original == device.Id || retained.Add(original)) continue;
            settings.Groups[device.Id] = device.Id;
            if (settings.Devices.TryGetValue(original, out var inherited))
                settings.Devices.TryAdd(device.Id, inherited with { Alias = null, ShowOnTaskbar = false, TaskbarColor = null });
        }
    }
}
