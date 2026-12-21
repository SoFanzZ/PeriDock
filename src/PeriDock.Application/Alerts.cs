using PeriDock.Core;

namespace PeriDock.Application;

public enum AlertSeverity { None, Low, Critical }
public sealed record Alert(string DeviceId, string Name, string Part, int Percent, AlertSeverity Severity,
    BatteryPosition Position = BatteryPosition.Unspecified, DeviceKind Kind = DeviceKind.Other);
public interface INotifications
{
    bool MayInterrupt { get; }
    bool TryNotify(Alert alert);
}

public static class Alerts
{
    public static AlertSeverity Evaluate(Cell cell, DeviceSettings options, AlertSeverity previous, DateTimeOffset now,
        bool mayInterrupt, out AlertSeverity next)
    {
        next = previous;
        if (options.Paused || cell.Percent is not int percent || !cell.IsValid) return AlertSeverity.None;
        if (percent >= options.Low + 5)
        {
            next = AlertSeverity.None;
            return AlertSeverity.None;
        }
        if (options.Muted || options.SnoozeUntil > now || !mayInterrupt ||
            cell.Charge is ChargeState.Unknown or ChargeState.Charging or ChargeState.Full)
            return AlertSeverity.None;
        var candidate = percent <= options.Critical ? AlertSeverity.Critical :
            percent <= options.Low ? AlertSeverity.Low : AlertSeverity.None;
        if (candidate <= previous) return AlertSeverity.None;
        next = candidate;
        return candidate;
    }

    // Only fresh cells of the selected route enter here. A hidden card still receives alerts.
    public static bool Review(DeviceCard card, Preferences preferences, INotifications sink, DateTimeOffset now) =>
        Review(card, preferences, sink, now, criticalOnly: null);

    internal static bool Review(DeviceCard card, Preferences preferences, INotifications sink, DateTimeOffset now,
        bool? criticalOnly)
    {
        if (card.Paused || card.Active.State != LinkState.Online || card.Active.Error != Failure.None) return false;
        bool changed = false;
        // Check the OS only if a cell reaches an actionable threshold.
        bool? allowed = null;
        foreach (var record in card.Active.Current.OrderBy(x => x.Value.Percent))
        {
            var cell = record.Value;
            if (criticalOnly.HasValue && criticalOnly.Value != (cell.Percent <= card.Options.Critical)) continue;
            var key = card.Id + "/" + cell.Part;
            var previous = preferences.Alerts.GetValueOrDefault(key);
            var severity = Evaluate(cell, card.Options, previous, now, true, out var next);
            if (severity != AlertSeverity.None && !(allowed ??= sink.MayInterrupt)) continue;
            if (next == previous) continue;
            if (severity != AlertSeverity.None && !sink.TryNotify(
                new Alert(card.Id, card.Title, cell.Part, cell.Percent!.Value, severity, cell.Position, card.Device.Kind))) continue;
            preferences.Alerts[key] = next;
            changed = true;
        }
        return changed;
    }
}
