using PeriDock.Core;

namespace PeriDock.Windows.Transport;

// Keep ownership local to one Battery Service. Windows may expose a partial
// cache containing only 2BED. Such a path never counts as a level subscription
// and its handle must not be mistaken for a 2A19 aggregate after rediscovery.
internal readonly record struct GattBatteryPath<T>(string Part, T? Level, T? Status) where T : class
{
    public T Primary => Level ?? Status!;
}

internal sealed class GattBatteryLayout<T>(int serviceCount, Func<T, ushort> handle) where T : class
{
    private readonly HashSet<ushort> seen = [];
    private readonly List<GattBatteryPath<T>> paths = [];
    public IReadOnlyList<GattBatteryPath<T>> Paths => paths;

    public void AddService(IReadOnlyList<T> levels, IReadOnlyList<T> statuses)
    {
        if (serviceCount is < 1 or > Observation.MaxParts ||
            levels.Count > Observation.MaxParts - paths.Count || statuses.Count > Observation.MaxParts)
            throw new DeviceException(Failure.InvalidReport);
        if (levels.Count == 0)
        {
            if (statuses.Count != 1) return;
            if (paths.Count == Observation.MaxParts) throw new DeviceException(Failure.InvalidReport);
            var only = statuses[0];
            paths.Add(new($"bas-S{Claim(only):X4}", null, only));
            return;
        }
        // A duplicate status or several gauges cannot be paired by order.
        var status = levels.Count == 1 && statuses.Count == 1 ? statuses[0] : null;
        if (status != null) Claim(status);
        foreach (var level in levels)
        {
            ushort id = Claim(level);
            var part = serviceCount == 1 && levels.Count == 1 ? Cell.Main : $"bas-{id:X4}";
            paths.Add(new(part, level, status));
        }
    }

    private ushort Claim(T characteristic)
    {
        ushort id = handle(characteristic);
        if (id == 0 || !seen.Add(id)) throw new DeviceException(Failure.InvalidReport);
        return id;
    }
}
