namespace PeriDock.Application;

// Capture the cards the user actually reviewed. Never persist these snapshots.
// A group id alone cannot distinguish a replug or a different set of members.
public sealed record ConnectionBinding(DeviceCard PrimaryCard, DeviceCard SecondaryCard, DeviceSettings Keep,
    BindingConflict? Confirmation = null, bool RequireSuggestion = false)
{
    public string Primary => PrimaryCard.Id;
    public string Secondary => SecondaryCard.Id;

    internal static bool StillCurrent(DeviceCard shown, DeviceCard current)
    {
        if (shown.Id != current.Id || shown.Options != current.Options ||
            shown.Channels.Count != current.Channels.Count ||
            shown.UndiscoveredChannels != current.UndiscoveredChannels ||
            shown.BoundConnections.Count != current.BoundConnections.Count) return false;

        // Order and level may change while the picker is open. Neither is
        // evidence that the underlying connection or chosen settings changed.
        foreach (var prior in shown.Channels)
        {
            var live = current.Channels.FirstOrDefault(c => c.Device.Key == prior.Device.Key);
            if (live == null || !live.SameConnection(prior) || live.TransportSession != prior.TransportSession ||
                live.Discovered != prior.Discovered || live.Device.PhysicalIdentity != prior.Device.PhysicalIdentity ||
                !live.Device.SameHardware(prior.Device)) return false;
        }
        foreach (var mode in shown.BoundConnections)
            if (!current.BoundConnections.Any(m => m.Id == mode.Id && m.Link == mode.Link &&
                m.CanDetach == mode.CanDetach && m.Kind == mode.Kind && m.Model == mode.Model)) return false;
        return true;
    }
}
