using PeriDock.Core;

namespace PeriDock.Application;

// Only the strip remembers a position. No Endpoint, measurement or history is
// retained here. Monotonic time prevents clock corrections extending a lease.
public sealed class TaskbarPresence
{
    private const long Lifetime = 120_000;
    private readonly Dictionary<string, Slot> slots = new(StringComparer.Ordinal);
    private int version;
    private readonly record struct Slot(ChannelKey Key, long Session, int Seen, long? Until);

    public long? NextExpiry { get; private set; }

    public IReadOnlyList<TaskbarDevice> Select(IReadOnlyList<DeviceCard> cards, bool paused,
        bool retain, long now)
    {
        NextExpiry = null;
        if (!retain || paused)
        {
            slots.Clear();
            return TaskbarDevices.Select(cards, paused);
        }
        version++;
        var selection = TaskbarDevices.SelectCore(cards, false, false, this, now);
        foreach (var pair in slots)
            if (pair.Value.Seen != version) slots.Remove(pair.Key);
        return selection;
    }

    internal void Remember(DeviceCard card)
    {
        if (card.Device is { Link: LinkKind.Receiver or LinkKind.NearLink, Kind: DeviceKind.Mouse or DeviceKind.Keyboard })
            slots[card.Id] = new(card.Device.Key, card.Active.TransportSession, version, null);
    }

    internal bool Wait(DeviceCard card, long now)
    {
        var link = card.Active;
        if (!slots.TryGetValue(card.Id, out var previous) || !link.Discovered || link.BusReleased ||
            link.Device.Key != previous.Key || link.TransportSession != previous.Session ||
            link.Device.PreviewProtocol && !link.PreviewEnabled ||
            !(link.Stale || link.Error == Failure.Disconnected || link is { State: LinkState.NoResponse, Error: Failure.Timeout or Failure.Pending } ||
              previous.Until.HasValue && link.Error == Failure.Pending)) return false;
        long end = previous.Until ?? now + Lifetime;
        if (now >= end) return false;
        slots[card.Id] = previous with { Seen = version, Until = end };
        NextExpiry = Math.Min(NextExpiry ?? end, end);
        return true;
    }

    public IReadOnlyList<TaskbarDevice> Expire(IReadOnlyList<TaskbarDevice> selection, long now)
    {
        if (NextExpiry == null || NextExpiry > now) return selection;
        NextExpiry = null;
        foreach (var (id, slot) in slots)
        {
            if (slot.Until is not long end) continue;
            if (end <= now) slots.Remove(id);
            else NextExpiry = Math.Min(NextExpiry ?? end, end);
        }
        return selection.Where(d => !d.WaitingForLink || slots.ContainsKey(d.Id)).ToArray();
    }
}
