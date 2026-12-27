using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public enum AlertSeverity { None, Low, Critical, Target, Full }
public enum LowNotice { None, Pending, Muted, Snoozed, ChargeUnknown, Powered, AlreadySent, QuietDischarge }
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
    internal static Cell? ForExplanation(ChannelView active, DeviceSettings options, string group,
        IReadOnlyDictionary<string, AlertSeverity> sent)
    {
        if (!active.CanUseReadings) return null;
        Cell? waiting = null, eligible = null, lowest = null;
        foreach (var sample in active.Current)
        {
            var cell = sample.Value;
            if (!ReadingPolicy.HasEvidence(sample) || cell.Percent is not int value || value > options.Low) continue;
            if (lowest == null || value < lowest.Percent) lowest = cell;
            if (cell.Charge is not (ChargeState.Discharging or ChargeState.NotCharging)) continue;
            if (eligible == null || value < eligible.Percent) eligible = cell;
            if (active.Current.Count == 1 || waiting != null && value >= waiting.Percent) continue;
            var candidate = value <= options.Critical ? AlertSeverity.Critical : AlertSeverity.Low;
            if (sent.GetValueOrDefault(group + "/" + cell.Part) < candidate) waiting = cell;
        }
        return waiting ?? eligible ?? lowest;
    }

    // Use the very same decision for the detail view and the notification. Pending
    // deliberately covers both the OS quiet period and an occupied balloon slot.
    public static LowNotice Explain(Cell cell, DeviceSettings options, AlertSeverity previous, DateTimeOffset now)
    {
        if (options.Paused || cell.Percent is not int value || !cell.IsValid || value > options.Low) return LowNotice.None;
        if (options.Muted) return LowNotice.Muted;
        if (options.QuietDischarge != null) return LowNotice.QuietDischarge;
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
        bool? criticalOnly, Action<DeviceCard, Cell, AlertSeverity>? accepted = null)
    {
        if (card.Paused || !card.Active.CanUseReadings) return false;
        bool changed = false;
        // Check the OS only if a cell reaches an actionable threshold.
        bool? allowed = null;
        foreach (var record in card.Active.Current.OrderBy(x => x.Value.Percent))
        {
            if (!ReadingPolicy.FreshAt(card.Active, record, now)) continue;
            var cell = record.Value;
            if (criticalOnly.HasValue && criticalOnly.Value != (cell.Percent <= card.Options.Critical)) continue;
            var key = card.Id + "/" + cell.Part;
            var previous = preferences.Alerts.GetValueOrDefault(key);
            var severity = Evaluate(cell, card.Options, previous, now, true, out var next);
            if (severity != AlertSeverity.None && !(allowed ??= sink.MayInterrupt)) continue;
            if (next == previous) continue;
            if (severity != AlertSeverity.None && !sink.TryNotify(
                new Alert(card.Id, card.Title, cell.Part, cell.Percent!.Value, severity, cell.Position, card.Device.Kind))) continue;
            if (next == AlertSeverity.None)
            {
                preferences.Alerts.Remove(key);
                BindingAlerts.Recover(preferences, card.Device.Id, cell);
            }
            else
            {
                preferences.Alerts[key] = next;
                BindingAlerts.Accepted(preferences, card, cell, next);
            }
            accepted?.Invoke(card, cell, next);
            changed = true;
        }
        return changed;
    }
}
