using PeriDock.Core;

namespace PeriDock.Application;

public sealed record TaskbarDevice(string Id, string Title, DeviceKind Kind, int? Percent, ChargeState Charge,
    bool Low, bool Critical, LinkKind Link, int? TaskbarColor = null, HeadsetLevels? Parts = null)
{
    public BatteryTier? Tier { get; init; }
    public bool WaitingForLink { get; init; }
    public ActivityIssue ActivityProblem { get; init; }
    public BatterySteps? Steps { get; init; }
    public bool ChargeOnly => Percent == null && Tier == null && Volts == null && Charging;
    public decimal? Volts { get; init; }
    public DeviceIcon Icon { get; init; }
    public DeviceIcon DisplayIcon => Icon.Resolve(Kind);
    public BatteryPosition Position { get; init; }
    // Measurement timestamps deliberately stay out of equality. An identical new
    // reading must not rebuild every taskbar tile.
    public string? HistoryChannel { get; init; }
    public string? HistoryPart { get; init; }
    public bool Charging => Charge == ChargeState.Charging;
    public bool Full => Charge == ChargeState.Full;
    public bool Warning => (Low || Tier is BatteryTier.Low or BatteryTier.Empty) && !Charging && !Full;
    public bool CriticalWarning => Warning && (Critical || Tier == BatteryTier.Empty);
    // The displayed cell keeps its own percentage, color and charge mark.
    // A separate indicator can call attention to a different discharging part.
    public HeadsetLevel? OtherWarning => !Warning && Parts?.LowestWarning is { } other &&
        other.Position != Position ? other : null;
    internal int Priority => CriticalWarning ? 2 : Warning ? 1 : 0;

    // A visible tile always reports the lowest cell. The overflow row has room for
    // just one status, so present the actionable cell with its own percentage.
    internal TaskbarDevice ForOverflow() => OtherWarning is { } part
        ? this with { Position = part.Position, Percent = part.Percent, Charge = part.Charge,
            Low = part.Low, Critical = part.Critical, HistoryChannel = null, HistoryPart = null }
        : this;
}

public static class TaskbarDevices
{
    public static bool OverflowWarning(IReadOnlyList<TaskbarDevice> devices, int visible) =>
        devices.Skip(visible).Any(d => d.Warning || d.Parts?.LowestWarning != null);

    // Prefer an actionable battery when available. Its value and charge state
    // must belong to the same component even on earbuds with a charging case.
    public static TaskbarDevice? OverflowMinimum(IReadOnlyList<TaskbarDevice> devices, int visible)
    {
        TaskbarDevice? lowest = null;
        for (int i = Math.Max(visible, 0); i < devices.Count; i++)
        {
            var tile = devices[i].ForOverflow();
            if (lowest == null || tile.Priority > lowest.Priority ||
                tile.Priority == lowest.Priority && (tile.Percent ?? 101) < (lowest.Percent ?? 101)) lowest = tile;
        }
        return lowest;
    }

    public static IEnumerable<TaskbarDevice> Overflow(IReadOnlyList<TaskbarDevice> devices, int visible) =>
        devices.Skip(visible).Select(d => d.ForOverflow()).OrderByDescending(d => d.Priority)
            .ThenBy(d => d.Percent ?? 101);

    public static IReadOnlyList<TaskbarDevice> Select(IReadOnlyList<DeviceCard> cards, bool paused) =>
        SelectCore(cards, paused, allVisible: false);

    public static IReadOnlyList<TaskbarDevice> ForGlance(IReadOnlyList<DeviceCard> cards, bool paused) =>
        SelectCore(cards, paused, allVisible: true);

    internal static TaskbarDevice[] SelectCore(IReadOnlyList<DeviceCard> cards, bool paused, bool allVisible,
        TaskbarPresence? presence = null, long now = 0)
    {
        if (paused) return [];
        List<(int Rank, int Order, TaskbarDevice Device)>? selected = null;
        foreach (var card in cards)
        {
            var options = card.Options;
            if ((allVisible ? card.PanelGroup == PanelGroup.Hidden : !options.ShowOnTaskbar) ||
                options.Hidden || card.Paused) continue;
            if (!card.Active.CanUseReadings || card.Active.Stale)
            {
                if (presence?.Wait(card, now) == true)
                {
                    selected ??= [];
                    selected.Add((options.TaskbarRank ?? int.MaxValue, options.Order,
                        new(card.Id, card.Title, card.Device.Kind, null, ChargeState.Unknown, false, false,
                            card.Device.Link) { Icon = options.Icon, WaitingForLink = true, ActivityProblem = card.Active.ActivityProblem }));
                }
                continue;
            }
            var minimum = card.ConfirmedBattery;
            // No percentage is implied by a voltage or a discrete controller tier.
            // Only single-component readings have an unambiguous non-numeric tile.
            if (minimum == null && card.Active.Current is [{ EvidenceAt: not null, Value: { IsValid: true,
                Percent: null } single }] && (single.Tier.HasValue || single.ChargeOnly || single.Volts is >= 0.01m and < 100m))
                minimum = single;
            if (minimum == null) continue;
            presence?.Remember(card);
            int? percent = minimum.Percent;
            var parts = HeadsetLevels.From(card);
            selected ??= [];
            selected.Add((options.TaskbarRank ?? int.MaxValue, options.Order, new(card.Id, card.Title, card.Device.Kind, percent,
                minimum.Charge, percent <= options.Low, percent <= options.Critical, card.Device.Link, options.TaskbarColor,
                parts)
            {
                Icon = options.Icon,
                Tier = percent == null ? minimum.Tier : null,
                Steps = percent == null ? minimum.Steps : null,
                Volts = percent == null && minimum.Tier == null ? minimum.Volts : null,
                Position = parts?.PositionOf(minimum) ?? BatteryPosition.Unspecified,
                HistoryChannel = minimum is { Percent: not null, Source: not Origin.Windows, SampledAt: not null } ? card.Device.Id : null,
                HistoryPart = minimum is { Percent: not null, Source: not Origin.Windows, SampledAt: not null } ? minimum.Part : null
            }));
        }

        // Keep devices in place even when the panel reorders them by battery level.
        if (selected is null) return [];
        if (selected.Count == 1) return [selected[0].Device];
        if (allVisible) return selected.Select(x => x.Device).OrderBy(x => x.Percent ?? 101)
            .ThenByDescending(x => x.Priority).ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return selected.OrderBy(x => x.Rank).ThenBy(x => x.Order)
            .ThenBy(x => x.Device.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Device.Id, StringComparer.Ordinal)
            .Select(x => x.Device).ToArray();
    }
}
