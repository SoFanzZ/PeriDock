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

// A move owns only the displayed rows. Other connections may be absent, hidden,
// unchecked or temporarily represented by a group, but still own their slots.
internal static class DeviceOrder
{
    public static void Assign(Preferences p, PanelGroup? panel, IReadOnlyList<string> rows)
    {
        var moving = rows.ToHashSet(StringComparer.Ordinal);
        var reserved = Ranks(p, panel).Where(pair => !moving.Contains(pair.Id)).Select(pair => pair.Rank).ToHashSet();
        int rank = 0;
        foreach (string id in rows)
        {
            while (reserved.Contains(rank)) rank++;
            Set(p, panel, id, rank++);
        }
    }

    private static void Set(Preferences p, PanelGroup? panel, string id, int rank)
    {
        if (panel is { } group)
            p.PanelPositions[id] = (p.PanelPositions.GetValueOrDefault(id) ?? new()).Set(group, rank);
        else
            p.Devices[id] = p.For(id) with { TaskbarRank = rank };
    }

    public static IEnumerable<(string Id, int Rank)> Ranks(Preferences p, PanelGroup? panel)
    {
        if (panel is { } group)
        {
            foreach (var (id, positions) in p.PanelPositions)
                if (positions.For(group) is int rank) yield return (id, rank);
        }
        else
        {
            foreach (var (id, device) in p.Devices)
                if (device.TaskbarRank is int rank) yield return (id, rank);
        }
    }

    // Previous builds could persist duplicate slots. Resolve the tie once, so
    // renaming a device or switching its active connection can no longer move it.
    public static void RepairDuplicates(Preferences p, IReadOnlySet<string>? imported = null)
    {
        Repair(null);
        foreach (var group in Enum.GetValues<PanelGroup>()) Repair(group);
        void Repair(PanelGroup? panel)
        {
            var ranks = Ranks(p, panel).ToArray();
            if (ranks.Select(x => x.Rank).Distinct().Count() == ranks.Length) return;
            // A partial backup cannot move a device outside its reviewed set.
            var reserved = ranks.Where(x => imported != null && !imported.Contains(x.Id)).Select(x => x.Rank).ToArray();
            var slots = Enumerable.Range(0, Preferences.DeviceLimit).Except(reserved).ToArray();
            int next = 0, remaining = ranks.Length - reserved.Length;
            foreach (var (id, rank) in ranks.Where(x => imported == null || imported.Contains(x.Id))
                .OrderBy(x => x.Rank).ThenBy(x => p.For(x.Id).Order)
                .ThenBy(x => x.Id, StringComparer.Ordinal))
            {
                // Preserve gaps unless the last devices would run out of slots.
                while (next < slots.Length - remaining && slots[next] < rank) next++;
                int available = slots[next++];
                remaining--;
                if (rank != available) Set(p, panel, id, available);
            }
        }
    }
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

            lastBinding?.RememberOrder(group, current);
            DeviceOrder.Assign(preferences, group, requested);
            preferences = preferences with { Sort = ListOrder.Custom };
            Save();
        }
        Changed?.Invoke();
        return true;
    }
}
