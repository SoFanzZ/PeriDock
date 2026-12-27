namespace PeriDock.Application;

public enum PanelGroup { Connected, Disconnected, Hidden }

// A local view preference, independent from sort positions or which devices are visible.
public sealed record PanelExpansion(bool Connected = true, bool Disconnected = true, bool Hidden = false);

// One immutable value per device, independent from DeviceSettings.Order (used by the taskbar).
public sealed record PanelPositions(int? Connected = null, int? Disconnected = null, int? Hidden = null)
{
    internal const int Limit = Preferences.DeviceLimit;
    internal bool IsValid => Valid(Connected) && Valid(Disconnected) && Valid(Hidden);
    private static bool Valid(int? position) => position == null || position is >= 0 and < Limit;

    internal int? For(PanelGroup group) => group switch
    {
        PanelGroup.Connected => Connected,
        PanelGroup.Disconnected => Disconnected,
        PanelGroup.Hidden => Hidden,
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };

    internal PanelPositions Set(PanelGroup group, int rank) => group switch
    {
        PanelGroup.Connected => this with { Connected = rank },
        PanelGroup.Disconnected => this with { Disconnected = rank },
        PanelGroup.Hidden => this with { Hidden = rank },
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };
}

public sealed partial class DeviceMonitor
{
    public void SetPanelExpansion(PanelExpansion expansion)
    {
        ArgumentNullException.ThrowIfNull(expansion);
        lock (sync)
        {
            if (disposed || preferences.Expansion == expansion) return;
            preferences = preferences with { Expansion = expansion };
            Save();
        }
    }

    public bool TrySetPanelOrder(PanelGroup group, IReadOnlyList<string> ids)
    {
        if (!Enum.IsDefined(group) || ids.Count is < 2 or > PanelPositions.Limit) return false;
        lock (sync)
        {
            if (disposed) return false;
            var requested = ids.ToArray();
            var current = Capture().Cards.Where(c => c.PanelGroup == group).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            if (current.Count != requested.Length || !current.SetEquals(requested)) return false;
            var positions = preferences.PanelPositions;
            if (positions.Count + current.Count(id => !positions.ContainsKey(id)) > PanelPositions.Limit) return false;

            // Refill only slots belonging to the current group. Temporarily absent devices
            // retain their original slots, and newly seen devices extend the list.
            var occupied = positions.Where(pair => !current.Contains(pair.Key))
                .Select(pair => pair.Value.For(group)).OfType<int>().ToHashSet();
            int rank = 0;
            foreach (var id in requested)
            {
                while (occupied.Contains(rank)) rank++;
                var previous = positions.GetValueOrDefault(id) ?? new PanelPositions();
                positions[id] = previous.Set(group, rank++);
            }
            preferences = preferences with { Sort = ListOrder.Custom };
            Save();
        }
        Changed?.Invoke();
        return true;
    }
}
