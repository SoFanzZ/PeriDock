using PeriDock.Core;

namespace PeriDock.Application;

// A charging cycle belongs to one physical channel, battery and configured target.
// A fresh reading below the target must be observed in this session. No startup or
// reconnect notification is inferred from a saved percentage.
internal sealed class ChargeReminders
{
    private readonly record struct Target(string Group, string Channel, string Part, int Level);
    private enum Phase { Armed, Reached, InitiallyReached, Done }
    private readonly Dictionary<Target, Phase> cycles = [];

    internal void Reset() => cycles.Clear();

    // Describe a *known* first reading at the target, not a later successful
    // crossing or a notification still queued by Windows. A multi-cell device
    // can have a different charge cycle per part, so don't infer a shared one.
    internal bool StartedAtTarget(string group, ChannelView view, int level)
    {
        if (level == 0 || !view.CanUseReadings ||
            view.Current is not [var sample] || !Eligible(sample)) return false;
        var key = new Target(group, view.Device.Id, sample.Value.Part, level);
        return cycles.TryGetValue(key, out var phase) ? phase == Phase.InitiallyReached : Reached(sample.Value, level);
    }

    private static bool Eligible(RecordedCell sample) => sample is
        { EvidenceAt: not null, Value: { Charge: ChargeState.Charging or ChargeState.Full,
            SampledAt: not null, Percent: not null, IsValid: true } };

    private static bool Reached(Cell cell, int level) => level == 100 ? cell.Charge == ChargeState.Full : cell.Percent >= level;

    // A disconnect and reconnect can both happen before the next UI review.
    internal void EndChannel(string channelId)
    {
        if (cycles.Count == 0) return;
        foreach (var key in cycles.Keys.Where(k => k.Channel == channelId).ToArray())
            cycles.Remove(key);
    }

    // Two notifications may be coalesced into a single desktop refresh. An
    // explicit unplug or absent ear ends its own cycle even between reviews.
    internal void EndInterruptedParts(string channelId, Telemetry samples)
    {
        if (cycles.Count == 0) return;
        foreach (var key in cycles.Keys)
            if (key.Channel == channelId && !samples.CanContinueCharge(key.Part)) cycles.Remove(key);
    }

    // Run under the monitor lock when live evidence is accepted. Notification
    // delivery still waits for a current, eligible snapshot in Review.
    internal void Observe(string group, ChannelView view, DeviceSettings options)
    {
        if (options.ChargeTarget == 0 || !view.CanUseReadings || options.Paused) return;
        foreach (var sample in view.Current)
            if (Eligible(sample))
                Advance(new(group, view.Device.Id, sample.Value.Part, options.ChargeTarget), sample.Value, options.Muted);
    }

    private Phase Advance(Target key, Cell cell, bool muted)
    {
        bool reached = Reached(cell, key.Level);
        if (!cycles.TryGetValue(key, out var state))
            state = reached ? Phase.InitiallyReached :
                cell.Charge == ChargeState.Charging ? Phase.Armed : Phase.Done;
        else if (state is Phase.Armed or Phase.Reached)
            state = !reached ? Phase.Armed : muted ? Phase.Done : Phase.Reached;
        cycles[key] = state;
        return state;
    }

    public void Review(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, INotifications sink)
    {
        HashSet<Target>? seen = null;
        foreach (var card in cards)
        {
            int level = card.Options.ChargeTarget;
            if (level == 0 || card.Paused || !card.Active.CanUseReadings) continue;
            foreach (var sample in card.Active.Current)
            {
                var cell = sample.Value;
                var key = new Target(card.Id, card.Device.Id, cell.Part, level);
                // A 2A19 level-only push does not announce a new charging cycle.
                // Preserve an existing phase without inferring power or firing a
                // reminder until the same live component confirms its state again.
                if (cell is { Source: Origin.Gatt, Charge: ChargeState.Unknown, Percent: not null } &&
                    cycles.ContainsKey(key))
                {
                    (seen ??= []).Add(key);
                    continue;
                }
                if (!Eligible(sample) || cell.Percent is not int percent) continue;
                (seen ??= []).Add(key);
                if (Advance(key, cell, card.Options.Muted) != Phase.Reached) continue;
                if (card.Options.SnoozeUntil > now || !sink.MayInterrupt) continue;
                var alert = new Alert(card.Id, card.Title, cell.Part, percent,
                    level == 100 ? AlertSeverity.Full : AlertSeverity.Target, cell.Position, card.Device.Kind);
                if (sink.TryNotify(alert)) cycles[key] = Phase.Done;
            }
        }
        if (seen == null) cycles.Clear();
        else if (cycles.Count != seen.Count)
            foreach (var key in cycles.Keys.Where(k => !seen.Contains(k)).ToArray()) cycles.Remove(key);
    }
}
