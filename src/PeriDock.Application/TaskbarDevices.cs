using PeriDock.Core;

namespace PeriDock.Application;

public sealed record TaskbarDevice(string Id, string Title, DeviceKind Kind, int Percent, ChargeState Charge,
    bool Low, bool Critical, LinkKind Link, int? TaskbarColor = null, HeadsetLevels? Parts = null)
{
    public bool Charging => Charge == ChargeState.Charging;
    public bool Full => Charge == ChargeState.Full;
    public bool Warning => Low && !Charging && !Full;
}

public static class TaskbarDevices
{
    public static bool OverflowWarning(IReadOnlyList<TaskbarDevice> devices, int visible) =>
        devices.Skip(visible).Any(d => d.Warning);

    public static IEnumerable<TaskbarDevice> Overflow(IReadOnlyList<TaskbarDevice> devices, int visible) =>
        devices.Skip(visible).OrderByDescending(d => d.Warning && d.Critical)
            .ThenByDescending(d => d.Warning).ThenBy(d => d.Percent);

    public static IReadOnlyList<TaskbarDevice> Select(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        if (paused) return [];
        List<(int Rank, int Order, TaskbarDevice Device)>? selected = null;
        foreach (var card in cards)
        {
            var options = card.Options;
            if (!options.ShowOnTaskbar || options.Hidden ||
                card.ConfirmedBattery is not { Percent: int percent } minimum) continue;

            selected ??= [];
            selected.Add((options.TaskbarRank ?? int.MaxValue, options.Order, new(card.Id, card.Title, card.Device.Kind, percent,
                minimum.Charge, percent <= options.Low, percent <= options.Critical, card.Device.Link, options.TaskbarColor,
                HeadsetLevels.From(card))));
        }

        // Keep devices in place even when the panel reorders them by battery level.
        if (selected is null) return [];
        if (selected.Count == 1) return [selected[0].Device];
        return selected.OrderBy(x => x.Rank).ThenBy(x => x.Order)
            .ThenBy(x => x.Device.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Device.Id, StringComparer.Ordinal)
            .Select(x => x.Device).ToArray();
    }
}
