using System.Text.Json.Serialization;
using PeriDock.Core;

namespace PeriDock.Application;

public enum ListOrder { Battery, Custom }
public enum ColorTheme { Jade, Graphite, Iris, Chestnut, Ocean, Rose }

// Presentation only. No adapter, matching, measurement or power logic uses this value.
public enum DeviceIcon { Automatic, Mouse, Keyboard, Headset, Earbuds, Gamepad, Speaker, Receiver }

public static class DeviceIcons
{
    public static DeviceIcon Resolve(this DeviceIcon choice, DeviceKind kind) => choice != DeviceIcon.Automatic
        ? choice : kind switch
        {
            DeviceKind.Mouse => DeviceIcon.Mouse,
            DeviceKind.Keyboard => DeviceIcon.Keyboard,
            DeviceKind.Headset => DeviceIcon.Headset,
            DeviceKind.Gamepad => DeviceIcon.Gamepad,
            _ => DeviceIcon.Receiver
        };
}

public sealed record DeviceSettings(string? Alias = null, int Order = 100, bool Hidden = false, bool Paused = false,
    bool Muted = false, int Low = 20, int Critical = 10, DateTimeOffset? SnoozeUntil = null, string? DriverUrl = null,
    bool ShowOnTaskbar = false, int? TaskbarColor = null, int ChargeTarget = 0, int? TaskbarRank = null)
{
    public DeviceIcon Icon { get; init; }
    public DischargeQuiet? QuietDischarge { get; init; }
    // Store opaque RGB independently of the desktop UI. Null follows the current taskbar style.
    internal static bool ValidTaskbarColor(int? rgb) => rgb is null or (>= 0 and <= 0xFFFFFF);

    public DeviceSettings WithAlias(string? name) =>
        this with { Alias = string.IsNullOrWhiteSpace(name) ? null : name.Trim() };

    public bool IsValid => Critical >= 0 && Low > Critical && Low <= 95 && Order is >= 0 and <= 9999
        && TaskbarRank is null or (>= 0 and < Preferences.DeviceLimit)
        && QuietDischarge is not { IsValid: false }
        && ValidTaskbarColor(TaskbarColor) && Enum.IsDefined(Icon) && ChargeTarget is 0 or 80 or 90 or 100
        && (Alias is null || (Alias.Length <= 60 && !Alias.Any(char.IsControl)))
        && (DriverUrl is null || DriverAddress.TryParse(DriverUrl, out _));
}

public sealed class DeviceCapacityException() : InvalidOperationException("No free device preference slots.");

// Reading permission follows one physical channel, never a card, alias or binding.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReadingChoice([property: JsonRequired] string Fingerprint, [property: JsonRequired] bool Enabled)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Protected { get; init; }

    internal bool IsValid => !(Enabled && Protected) && Fingerprint is { Length: 64 } &&
        Fingerprint.All(char.IsAsciiHexDigitUpper);

    internal static bool ValidChannel(string id) =>
        ChannelKey.TryParse(id, out var channel) && channel.Child == null && channel.Slot is null or 1 &&
        channel.Link is LinkKind.Receiver or LinkKind.Cable or LinkKind.Usb or LinkKind.NearLink &&
        channel.Instance.Length == 32 && channel.Instance.All(char.IsAsciiHexDigitUpper);
}

public sealed record Preferences
{
    internal const int DeviceLimit = 500;
    internal const int AlertLimit = 2000;
    internal static bool HasRoom<T>(Dictionary<string, T> items, string id) =>
        items.Count < DeviceLimit || items.ContainsKey(id);

    internal void SetDevice(string id, DeviceSettings value)
    {
        if (!HasRoom(Devices, id)) throw new DeviceCapacityException();
        Devices[id] = value;
    }

    public const int CurrentSchema = 11;
    public int Schema { get; init; } = CurrentSchema;
    public ListOrder Sort { get; init; }
    public PanelExpansion Expansion { get; init; } = new();
    public ColorTheme Theme { get; init; }
    public GlanceShortcut GlanceKey { get; init; }
    public int GlanceSeconds { get; init; } = GlanceDuration.Default;
    public bool TransparentTaskbar { get; init; } = true;
    public TaskbarPreferences Taskbar { get; init; } = new();
    public bool CheckUpdatesOnStartup { get; init; } = true;
    public bool PreferGitee { get; init; }
    public string? Pinned { get; init; }
    // Null is a legacy installation. Once a recovery is committed this
    // selector travels atomically with its settings, never with the export.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AlternateRollback { get; init; }
    public Dictionary<string, DeviceSettings> Devices { get; init; } = [];
    public Dictionary<string, PanelPositions> PanelPositions { get; init; } = [];
    public Dictionary<string, string> Groups { get; init; } = [];
    public HashSet<string> PreviouslySeparate { get; init; } = [];
    public Dictionary<string, string> Bindings { get; init; } = [];
    public Dictionary<string, ConnectionInfo> KnownConnections { get; init; } = [];
    internal const int SuggestionLimit = 128;
    public List<string> DismissedAssociations { get; init; } = [];
    public bool AutomaticReading { get; init; } = true;
    public Dictionary<string, ReadingChoice> ReadingChoices { get; init; } = [];
    public Dictionary<string, int> OfflineLevels { get; init; } = [];
    public Dictionary<string, AlertSeverity> Alerts { get; init; } = [];
    // Per-channel origins only while manually grouped. Alerts remains the live
    // card-level latch, including for settings written by earlier versions.
    public Dictionary<string, AlertSeverity> BoundAlerts { get; init; } = [];
    public Dictionary<string, IReadOnlyList<RecordedCell>> Last { get; init; } = [];
    public bool HistoryEnabled { get; init; }
    public bool GamepadsEnabled { get; init; }
    public bool HistoryPaused { get; init; }
    public int HistoryDays { get; init; } = BatteryHistory.DefaultDays;
    // DeviceSettings is immutable. Most automatically discovered devices have no overrides.
    public ReminderTemplate Reminders { get; init; } = ReminderTemplate.Standard;
    public DeviceSettings For(string deviceId) => Devices.GetValueOrDefault(deviceId) ?? Reminders.Options;

    internal IEnumerable<string> ImplicitDevices(IEnumerable<string> active) =>
        active.Concat(KnownConnections.Keys).Concat(Last.Keys)
            .Concat(Groups.Keys).Concat(Groups.Values).Concat(PanelPositions.Keys)
            .Distinct(StringComparer.Ordinal).Where(id => !Devices.ContainsKey(id));

    public Preferences Copy() => this with
    {
        Devices = new(Devices), PanelPositions = new(PanelPositions),
        Groups = new(Groups), PreviouslySeparate = new(PreviouslySeparate),
        DismissedAssociations = [.. DismissedAssociations],
        Bindings = new(Bindings), KnownConnections = new(KnownConnections), ReadingChoices = new(ReadingChoices),
        OfflineLevels = new(OfflineLevels),
        Alerts = new(Alerts), BoundAlerts = new(BoundAlerts), Last = new(Last)
    };
}

public sealed record BoundConnection(string Id, LinkKind Link, bool Active, bool Discovered, bool CanDetach)
{
    // Display and matching only. Missing channels use the existing catalogue, never a stored OS name.
    public DeviceKind Kind { get; init; }
    public string? Model { get; init; }
    // The capability view may indicate prior success, never the saved level.
    public bool PreviouslyRead { get; init; }
}

public sealed record DeviceCard(string Id, string Title, DeviceSettings Options, ChannelView Active,
    IReadOnlyList<ChannelView> Channels, bool Pinned)
{
    // Persisted manual associations survive a restart even if only one channel is discoverable.
    public int UndiscoveredChannels { get; init; }
    public IReadOnlyList<LinkKind> MissingLinks { get; init; } = [];
    public IReadOnlyList<BoundConnection> BoundConnections { get; init; } = [];
    public Cell? NoticeBattery { get; init; }
    public AlertSeverity LastNotice { get; init; }
    public bool CanSplit => Channels.Count + UndiscoveredChannels > 1;
    // A shared receiver address is a slot, not the identity of the paired peripheral.
    // A single HID++ endpoint may lack the optional ID getter. In that case a
    // validated first report suffices. Ordinary radios have ReceiverSlots == 0.
    public bool NeedsReceiverIdentity => Channels.Any(c =>
        c.Device is { ReceiverSlots: > 0, FixedReceiverRoles: false, Key.Child: null } &&
        (c.Device.ReceiverSlots > 1 || c.Last.Count == 0));
    public bool AllowsBinding => !NeedsReceiverIdentity && !Channels.Any(c => c.Device.FixedReceiverRoles ||
        c.Device is { Link: LinkKind.Receiver, UsbMatch: UsbMatch.LayoutMismatch or UsbMatch.Ambiguous });
    public bool Online => !Paused && Active.Discovered && Active.State == LinkState.Online &&
        !Active.ExpiredReceiver && Active.Error != Failure.Disconnected;
    public int? Percent => Online ? Active.Percent : null;
    public bool Paused => Options.Paused || Active.Paused;
    public bool UnnamedUsb => Device.Link == LinkKind.Usb && Device.Kind == DeviceKind.Other && Options.Alias == null &&
        !Device.StandardBatteryPreview && Device.UsbProperty != UsbBatteryProperty.Available;
    public PanelGroup PanelGroup => Options.Hidden || !CanSplit &&
        (Active.Error == Failure.Unsupported && !(Online && Device.ConfirmsPresence) || UnnamedUsb)
        ? PanelGroup.Hidden : Online ? PanelGroup.Connected : PanelGroup.Disconnected;
    internal PanelPositions? Positions { get; init; }
    public int? PanelRank => Positions?.For(PanelGroup);
    // The tray tooltip and the taskbar must use the same fresh cell for both charge and level.
    public Cell? ConfirmedBattery => Online && Active.DisplayReading?.Value is { Percent: not null } cell ? cell : null;
    public bool IsLow => Percent <= Options.Low;
    public bool IsCritical => Percent <= Options.Critical;
    public Endpoint Device => Active.Device;
}

public static class DeviceLayout
{
    // Only protocol-confirmed identity may join distinct transports automatically.
    public static string GroupOf(Endpoint endpoint, Preferences settings) =>
        settings.Groups.Count == 0 ? DefaultGroup(endpoint) : settings.Groups.GetValueOrDefault(endpoint.Id) ?? DefaultGroup(endpoint);

    private static string DefaultGroup(Endpoint endpoint) =>
        endpoint.ConfirmedIdentity is { Length: > 0 } identity ? "confirmed-" + identity : endpoint.Id;

    public static IReadOnlyList<DeviceCard> Cards(IEnumerable<ChannelView> channels, Preferences settings)
    {
        var saved = settings.Groups.Count == 0 ? null :
            settings.Groups.ToLookup(p => p.Value, p => p.Key, StringComparer.Ordinal);
        var cards = channels.GroupBy(c => GroupOf(c.Device, settings)).Select(group =>
        {
            var options = settings.For(group.Key);
            // A single connection has no priority contest. For multiple modes
            // use the same stable ordering, comparing only until a tie breaks.
            ChannelView[] ordered = group is IList<ChannelView> { Count: 1 } one
                ? [one[0]] : group.Order(ConnectionPriority).ToArray();
            var active = ordered[0];
            var members = saved?[group.Key] ?? [];
            string[] missing = saved == null ? [] : MissingConnections(members, ordered);
            BoundConnection[] bound = ordered.Length + missing.Length < 2
                ? [] : DescribeConnections(ordered, missing, settings, group.Key);
            var notice = Alerts.ForExplanation(active, options, group.Key, settings.Alerts);
            var name = options.Alias;
            if (string.IsNullOrWhiteSpace(name))
            {
                // Keep the catalogue model while the active mode changes, unless a user alias wins.
                name = (active.Device.Link == LinkKind.Receiver || active.Device.IsBluetooth) && bound.Length > 1
                    ? members.Select(id => settings.KnownConnections.GetValueOrDefault(id))
                        .FirstOrDefault(c => c is { CableModel: not null } && c.Kind == active.Device.Kind &&
                            c.Vendor == active.Device.Vendor)?.CableModel
                    : null;
                // The USB product is useful on screen. Only a catalogue label may be remembered.
                name ??= active.Device.FamilyMatch && !string.IsNullOrWhiteSpace(active.Device.Name)
                    ? active.Device.Name : active.Device.Label ?? active.Device.Name;
            }
            return new DeviceCard(group.Key, name,
                options, active, ordered, settings.Pinned == group.Key)
            {
                NoticeBattery = notice,
                LastNotice = notice != null
                    ? settings.Alerts.GetValueOrDefault(group.Key + "/" + notice.Part) : AlertSeverity.None,
                Positions = settings.PanelPositions.GetValueOrDefault(group.Key),
                UndiscoveredChannels = missing.Length,
                BoundConnections = bound,
                MissingLinks = missing.Length == 0 ? [] : bound.Skip(ordered.Length).Select(c => c.Link).ToArray()
            };
        });
        return (settings.Sort == ListOrder.Custom
            ? cards.OrderBy(x => x.Options.Order)
            : cards.OrderBy(x => x.Percent ?? int.MaxValue))
            .ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
    }

    private static readonly IComparer<ChannelView> ConnectionPriority =
        Comparer<ChannelView>.Create(CompareConnections);

    private static int CompareConnections(ChannelView a, ChannelView b)
    {
        static bool Live(ChannelView c) => c.Discovered && !c.Paused && c.State == LinkState.Online && !c.ExpiredReceiver;
        static bool Measured(ChannelView c)
        {
            for (int i = 0; i < c.Current.Count; i++)
                if (c.Current[i].Value.SampledAt.HasValue) return true;
            return false;
        }

        int order = (b.DisplayReading != null).CompareTo(a.DisplayReading != null);
        if (order == 0) order = Live(b).CompareTo(Live(a));
        if (order == 0) order = (b.State != LinkState.Offline).CompareTo(a.State != LinkState.Offline);
        // An absent cable must never outrank a present but sleeping receiver.
        if (order == 0) order = (b.Discovered && !b.Paused).CompareTo(a.Discovered && !a.Paused);
        if (order == 0) order = (!b.Paused && b.Device.IsWired).CompareTo(!a.Paused && a.Device.IsWired);
        if (order == 0) order = Measured(b).CompareTo(Measured(a));
        if (order == 0) order = Nullable.Compare(b.LastSuccess, a.LastSuccess);
        return order != 0 ? order : string.CompareOrdinal(a.Device.Id, b.Device.Id);
    }

    private static string[] MissingConnections(IEnumerable<string> members, ChannelView[] live)
    {
        List<string>? missing = null;
        foreach (string id in members)
        {
            bool present = false;
            foreach (var member in live)
                if (member.Device.Id == id) { present = true; break; }
            if (!present) (missing ??= []).Add(id);
        }
        return missing?.ToArray() ?? [];
    }

    private static BoundConnection[] DescribeConnections(ChannelView[] ordered, string[] missing,
        Preferences settings, string group)
    {
        int total = ordered.Length + missing.Length;
        bool manual = total > 2 && ordered.All(c => c.Device.ConfirmedIdentity == null &&
            settings.Groups.GetValueOrDefault(c.Device.Id) == group) && !group.StartsWith("confirmed-", StringComparison.Ordinal);
        var result = new BoundConnection[total];
        int count = 0;
        foreach (var c in ordered)
            result[count++] = new(c.Device.Id, c.Device.Link, ReferenceEquals(c, ordered[0]), c.State != LinkState.Offline, manual)
            {
                Kind = c.Device.Kind, Model = string.IsNullOrWhiteSpace(c.Device.Label) ? c.Device.Name : c.Device.Label
            };
        foreach (var id in missing)
        {
            if (!ChannelKey.TryParse(id, out var key)) continue;
            var known = settings.KnownConnections.GetValueOrDefault(id);
            result[count++] = new(id, key.Link, false, false, manual)
            {
                Kind = known?.Kind ?? DeviceKind.Other, Model = known?.DisplayName(key.Link),
                PreviouslyRead = settings.Last.GetValueOrDefault(id)?.Any(c =>
                    c is { EvidenceAt: not null, Value: { IsValid: true, Percent: not null } }) == true
            };
        }
        return count == total ? result : result[..count];
    }

    public static DeviceCard? TrayCard(IReadOnlyList<DeviceCard> cards)
    {
        DeviceCard? first = null, lowest = null;
        int minimum = 101;
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (card.Options.Hidden) continue;
            if (card.Pinned) return card;
            if (!card.Online || card.Active.DisplayReading is not { } sample) continue;
            first ??= card;
            if (sample.Value.Percent is not int level || level >= minimum) continue;
            minimum = level;
            lowest = card;
        }
        return lowest ?? first;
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
                settings.Devices.TryAdd(device.Id, inherited with
                    { Alias = null, ShowOnTaskbar = false, TaskbarColor = null, TaskbarRank = null });
        }
    }
}
