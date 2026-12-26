using PeriDock.Core;

namespace PeriDock.Application;

public enum AlertSeverity { None, Low, Critical, Target, Full }
public enum LowNotice { None, Pending, Muted, Snoozed, ChargeUnknown, Powered, AlreadySent }
public sealed record Alert(string DeviceId, string Name, string Part, int Percent, AlertSeverity Severity,
    BatteryPosition Position = BatteryPosition.Unspecified, DeviceKind Kind = DeviceKind.Other);
public interface INotifications
{
    bool MayInterrupt { get; }
    // True accepts a request for deduplication. The shell may still suppress the banner.
    bool TryNotify(Alert alert);
}

public static class Alerts
{
    // When a lower cell is charging, explain the alert for the lowest cell that can
    // still trigger a notification. A quiet or previously requested alert keeps its own key.
    internal static Cell? ForExplanation(ChannelView active, DeviceSettings options)
    {
        if (active.Paused || active.BusReleased || active.State != LinkState.Online || active.Error != Failure.None)
            return null;
        Cell? eligible = null, lowest = null;
        foreach (var sample in active.Current)
        {
            var cell = sample.Value;
            if (!sample.EvidenceAt.HasValue || cell.Percent is not int value || value > options.Low || !cell.IsValid) continue;
            if (lowest == null || value < lowest.Percent) lowest = cell;
            if (cell.Charge is ChargeState.Discharging or ChargeState.NotCharging &&
                (eligible == null || value < eligible.Percent)) eligible = cell;
        }
        return eligible ?? lowest;
    }

    // Use the very same decision for the detail view and the notification. Pending
    // deliberately covers both the OS quiet period and an occupied balloon slot.
    public static LowNotice Explain(Cell cell, DeviceSettings options, AlertSeverity previous, DateTimeOffset now)
    {
        if (options.Paused || cell.Percent is not int value || !cell.IsValid || value > options.Low) return LowNotice.None;
        if (options.Muted) return LowNotice.Muted;
        if (options.SnoozeUntil > now) return LowNotice.Snoozed;
        if (cell.Charge == ChargeState.Unknown) return LowNotice.ChargeUnknown;
        if (cell.Charge is ChargeState.Charging or ChargeState.Full) return LowNotice.Powered;
        var severity = value <= options.Critical ? AlertSeverity.Critical : AlertSeverity.Low;
        return severity <= previous ? LowNotice.AlreadySent : LowNotice.Pending;
    }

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
        if (!mayInterrupt || Explain(cell, options, previous, now) != LowNotice.Pending)
            return AlertSeverity.None;
        var candidate = percent <= options.Critical ? AlertSeverity.Critical : AlertSeverity.Low;
        next = candidate;
        return candidate;
    }

    // Only fresh cells of the selected route enter here. A hidden card still receives alerts.
    public static bool Review(DeviceCard card, Preferences preferences, INotifications sink, DateTimeOffset now) =>
        Review(card, preferences, sink, now, criticalOnly: null);

    internal static bool Review(DeviceCard card, Preferences preferences, INotifications sink, DateTimeOffset now,
        bool? criticalOnly)
    {
        if (card.Paused || card.Active.BusReleased || card.Active.State != LinkState.Online || card.Active.Error != Failure.None) return false;
        bool changed = false;
        // Check the OS only if a cell reaches an actionable threshold.
        bool? allowed = null;
        foreach (var record in card.Active.Current.OrderBy(x => x.Value.Percent))
        {
            if (record.EvidenceAt is not { } evidence || evidence > now) continue;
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
