using PeriDock.Core;

namespace PeriDock.Application;

// A charging cycle belongs to one physical channel, battery and configured target.
// A fresh reading below the target must be observed in this session. No startup or
// reconnect notification is inferred from a saved percentage.
internal sealed class ChargeReminders
{
    private readonly record struct Target(string Group, string Channel, string Part, int Level);
    private enum Phase { Armed, Reached, Done }
    private readonly Dictionary<Target, Phase> cycles = [];

    internal void Reset() => cycles.Clear();

    public void Review(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, INotifications sink)
    {
        HashSet<Target>? seen = null;
        foreach (var card in cards)
        {
            int level = card.Options.ChargeTarget;
            if (level == 0 || !card.Online || card.Active.BusReleased || card.Active.Error != Failure.None) continue;
            foreach (var sample in card.Active.Current)
            {
                var cell = sample.Value;
                if (cell.Charge is not (ChargeState.Charging or ChargeState.Full) ||
                    sample.EvidenceAt is null || cell.SampledAt is null || !cell.IsValid || cell.Percent is not int percent)
                    continue;
                var key = new Target(card.Id, card.Device.Id, cell.Part, level);
                (seen ??= []).Add(key);
                bool reached = level == 100 ? cell.Charge == ChargeState.Full : percent >= level;
                if (!cycles.TryGetValue(key, out var state))
                {
                    cycles[key] = !reached && cell.Charge == ChargeState.Charging ? Phase.Armed : Phase.Done;
                    continue;
                }
                if (state == Phase.Done) continue;
                if (!reached)
                {
                    cycles[key] = Phase.Armed;
                    continue;
                }
                cycles[key] = Phase.Reached;
                if (card.Options.Muted)
                {
                    cycles[key] = Phase.Done;
                    continue;
                }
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
