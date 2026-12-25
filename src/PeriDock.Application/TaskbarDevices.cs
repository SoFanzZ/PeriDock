using PeriDock.Core;

namespace PeriDock.Application;

public sealed record TaskbarDevice(string Id, string Title, DeviceKind Kind, int Percent, bool Charging, bool Low, bool Critical);

public static class TaskbarDevices
{
    public static IReadOnlyList<TaskbarDevice> Select(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        if (paused) return [];
        List<(int Order, TaskbarDevice Device)>? selected = null;
        foreach (var card in cards)
        {
            var options = card.Options;
            if (!options.ShowOnTaskbar || options.Hidden || !card.Online ||
                card.Active.BusReleased || card.Active.Error != Failure.None) continue;

            // DeviceLayout already chose the active transport. Only Current has passed freshness checks.
            var minimum = card.Active.Current
                .Where(c => c.EvidenceAt.HasValue && c.Value is { Percent: not null, IsValid: true })
                .MinBy(c => c.Value.Percent);
            if (minimum?.Value.Percent is not int percent) continue;

            selected ??= [];
            selected.Add((options.Order, new(card.Id, card.Title, card.Device.Kind, percent,
                minimum.Value.Charge == ChargeState.Charging, percent <= options.Low, percent <= options.Critical)));
        }

        // Keep devices in place even when the panel reorders them by battery level.
        if (selected is null) return [];
        if (selected.Count == 1) return [selected[0].Device];
        return selected.OrderBy(x => x.Order)
            .ThenBy(x => x.Device.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Device.Id, StringComparer.Ordinal)
            .Select(x => x.Device).ToArray();
    }
}
