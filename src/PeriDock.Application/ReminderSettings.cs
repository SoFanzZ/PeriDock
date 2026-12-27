using PeriDock.Core;

namespace PeriDock.Application;

public sealed record ReminderTemplate
{
    public int Low { get; }
    public int Critical { get; }
    internal DeviceSettings Options { get; }
    internal bool IsValid => Critical >= 0 && Low > Critical && Low <= 95;
    public static ReminderTemplate Standard { get; } = new(20, 10);

    public ReminderTemplate(int low, int critical) =>
        (Low, Critical, Options) = (low, critical, new(Low: low, Critical: critical));
}

// Silence low and critical reminders for this discharge, not charge targets.
// A full case, a cached percentage, or a USB cable alone cannot end the quiet period.
public sealed record DischargeQuiet(DateTimeOffset Since, int ResumeAt, string Components)
{
    internal bool IsValid => Since > DateTimeOffset.MinValue && ResumeAt is >= 5 and <= 105 &&
        Components is { Length: > 0 and <= 1600 } && !Components.Any(char.IsControl);

    private static bool Eligible(DeviceCard card) => !card.Paused &&
        card.Active is { CanUseReadings: true, Current.Count: > 0 };

    private static bool Main(Cell cell) => cell.Position == BatteryPosition.Main ||
        cell is { Position: BatteryPosition.Unspecified, Part: Cell.Main };

    private static string Component(Cell cell) => cell.Position == BatteryPosition.Unspecified
        ? $"p{cell.Part.Length}:{cell.Part}" : $"b{(int)cell.Position}";

    private static string Signature(IReadOnlyList<RecordedCell> cells)
    {
        // A single main battery can change transport, but never substitute an
        // aggregate reading for one ear, or the case for a missing ear.
        if (cells is [var single] && Main(single.Value)) return "main";
        return string.Concat(cells.Select(c => Component(c.Value)).Order(StringComparer.Ordinal));
    }

    // Match whole, length-prefixed part tokens in the original sorted order.
    // Unrelated arrivals are harmless. A missing or ambiguous original cannot
    // be replaced by the case, an aggregate, or a substring of another ID.
    private IReadOnlyList<RecordedCell> OriginalParts(IReadOnlyList<RecordedCell> current)
    {
        if (Components == "main")
        {
            RecordedCell? match = null;
            foreach (var item in current)
            {
                if (!Main(item.Value)) continue;
                if (match != null) return [];
                match = item;
            }
            return match == null ? [] : [match];
        }
        if (Signature(current) == Components) return current;
        List<RecordedCell> matches = [];
        int offset = 0;
        string? previous = null;
        foreach (var pair in current.Select(c => (Code: Component(c.Value), Sample: c)).OrderBy(p => p.Code, StringComparer.Ordinal))
        {
            if (pair.Code == previous && !Components.AsSpan(offset).StartsWith(pair.Code, StringComparison.Ordinal)) return [];
            if (!Components.AsSpan(offset).StartsWith(pair.Code, StringComparison.Ordinal)) continue;
            matches.Add(pair.Sample);
            offset += pair.Code.Length;
            previous = pair.Code;
        }
        return offset == Components.Length ? matches : [];
    }

    public static bool CanBegin(DeviceCard card) => Eligible(card) && !card.Options.Muted &&
        card.Active.Current.Any(c => c is { EvidenceAt: not null, Value: { IsValid: true, Percent: not null,
            Charge: not (ChargeState.Charging or ChargeState.Full) } });

    internal static DischargeQuiet? Begin(DeviceCard card, DateTimeOffset now)
    {
        if (!CanBegin(card)) return null;
        var parts = card.Active.Current.Where(c => c.Value.Charge is not (ChargeState.Charging or ChargeState.Full)
            && c.EvidenceAt <= now && c.Value.IsValid && c.Value.Percent != null).ToArray();
        int? minimum = parts.Min(c => c.Value.Percent);
        return minimum.HasValue ? new(now, Math.Max(minimum.Value, card.Options.Low) + 5, Signature(parts)) : null;
    }

    internal DischargeQuiet? Review(DeviceCard card, DateTimeOffset now)
    {
        if (!Eligible(card)) return this;
        var parts = OriginalParts(card.Active.Current);
        if (parts.Count == 0 || parts.Any(c => !c.Value.IsValid || c.Value.ReadAt > now ||
            c.EvidenceAt is not { } t || t > now)) return this;
        // A live charging signal can replace the gauge entirely. A bare
        // cable, old Windows property or another component cannot do this.
        if (parts.All(c => c.EvidenceAt > Since && c.Value.Percent >= ResumeAt ||
            c.Value.Charge is ChargeState.Charging or ChargeState.Full &&
            (c.PowerObservedAt ?? c.Value.SampledAt) is { } sample && sample > Since && sample <= now))
            return null;
        // If muted at a high level, allow recovery at the normal threshold once
        // the device has actually dropped into the low range.
        if (ResumeAt > card.Options.Low + 5 && parts.Any(c => c.EvidenceAt > Since && c.Value.Percent <= card.Options.Low))
            return this with { ResumeAt = card.Options.Low + 5 };
        return this;
    }
}

public sealed partial class DeviceMonitor
{
    public bool TrySetReminderTemplate(ReminderTemplate value)
    {
        lock (sync)
        {
            if (disposed || !value.IsValid) return false;
            if (preferences.Reminders == value) return true;
            // Save the previous default only for already known devices. An
            // interrupted change or a full table cannot partially apply the template.
            var existing = preferences.ImplicitDevices(routes.Values.Where(DisplayRoute).Select(Group)).ToArray();
            if (existing.Length + preferences.Devices.Count > Preferences.DeviceLimit) return false;
            foreach (string id in existing) preferences.Devices[id] = preferences.Reminders.Options;
            preferences = preferences with { Reminders = value };
            Save();
        }
        Changed?.Invoke();
        return true;
    }

    public bool TryQuietDischarge(string id, bool enabled)
    {
        lock (sync)
        {
            if (disposed || Snapshot().FirstOrDefault(c => c.Id == id) is not { } card ||
                !Preferences.HasRoom(preferences.Devices, id)) return false;
            var quiet = enabled ? DischargeQuiet.Begin(card, time.GetUtcNow()) : null;
            if (enabled && (suspended || quiet == null || card.Options.QuietDischarge != null) ||
                !enabled && card.Options.QuietDischarge == null) return false;
            preferences.SetDevice(id, card.Options with { QuietDischarge = quiet });
            Save();
        }
        Changed?.Invoke();
        return true;
    }

    // The UI may coalesce charging and discharging pushes into a single render.
    // Only consult the selected channel and its matching, still-live components.
    private bool ReviewSample(Route route)
    {
        var id = Group(route);
        var options = preferences.For(id);
        var change = lastBinding is { Expires.Due: false } undo && undo.Primary == id ? undo : null;
        if (options.ChargeTarget == 0 && options.QuietDischarge == null &&
            preferences.Alerts.Count == 0 && preferences.BoundAlerts.Count == 0 && change == null) return false;

        // An independent device can use its own immutable view. In a group,
        // only the route that wins the real display selection may rearm it.
        var now = time.GetUtcNow();
        DeviceCard? card = null;
        if (options.QuietDischarge != null || route.Device.ConfirmedIdentity != null ||
            preferences.Groups.ContainsKey(route.Device.Id))
        {
            var snapshot = Capture();
            now = snapshot.CapturedAt;
            card = snapshot.Cards.FirstOrDefault(c => c.Id == id && c.Device.Id == route.Device.Id);
            if (card == null) return false;
        }
        var view = card?.Active ?? route.Samples.View(route.Device, Paused(route), now);
        if (!view.CanUseReadings) return false;
        bool changed = false;
        chargeReminders.Observe(id, view, options);
        if (preferences.Alerts.Count != 0 || preferences.BoundAlerts.Count != 0 || change != null)
        {
            foreach (var sample in view.Current)
            {
                var cell = sample.Value;
                if (sample.EvidenceAt is not { } evidence || evidence > now || !cell.IsValid || !cell.Percent.HasValue)
                    continue;
                change?.RecordAlert(id, view.Device.Id, cell, AlertSeverity.None);
                changed |= BindingAlerts.Recover(preferences, view.Device.Id, cell);
                if (cell.Percent >= options.Low + 5 && preferences.Alerts.Count != 0)
                    changed |= preferences.Alerts.Remove(id + "/" + cell.Part);
            }
        }
        if (options.QuietDischarge is { } current && card != null)
        {
            var next = current.Review(card, now);
            if (next != current)
            {
                preferences.SetDevice(id, options with { QuietDischarge = next });
                changed = true;
            }
        }
        return changed;
    }

    private bool ReviewDischargeQuiet(DeviceSnapshot snapshot)
    {
        bool changed = false;
        foreach (var card in snapshot.Cards)
        {
            if (card.Options.QuietDischarge is not { } current) continue;
            var next = current.Review(card, snapshot.CapturedAt);
            if (next == current) continue;
            preferences.SetDevice(card.Id, card.Options with { QuietDischarge = next });
            changed = true;
        }
        return changed;
    }
}
