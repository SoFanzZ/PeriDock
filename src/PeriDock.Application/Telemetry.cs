using PeriDock.Core;

namespace PeriDock.Application;

public sealed record RecordedCell(Cell Value, DateTimeOffset? EvidenceAt, int? SupersededWindowsPercent = null)
{
    public bool IsFresh(DateTimeOffset now, TimeSpan maxAge) =>
        EvidenceAt is { } when && when <= now && now - when <= maxAge;
}

public sealed record ChannelView(Endpoint Device, LinkState State, Failure Error, IReadOnlyList<RecordedCell> Last,
    IReadOnlyList<RecordedCell> Current, bool Paused, bool PreviewEnabled = false, DeviceFeatures? Features = null,
    Capability Capabilities = Capability.None)
{
    public DateTimeOffset? LastSuccess => Last.Select(x => x.EvidenceAt).Max();
    public int? Percent => Current.Select(c => c.Value.Percent).Min();
    public bool Stale => !Paused && State == LinkState.Online && Error == Failure.None && Last.Count > 0 && Current.Count == 0;
}

/// <summary>Only touched by the monitor under its state lock. Failed samples never overwrite accepted data.</summary>
public sealed class Telemetry
{
    private readonly Dictionary<string, RecordedCell> accepted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> pendingZeros = new(StringComparer.Ordinal);
    internal bool HasPendingZero => pendingZeros.Count != 0;
    private readonly HashSet<string> live = new(StringComparer.Ordinal);
    private LinkState state;
    private DeviceFeatures? features;
    private Failure error = Failure.Unavailable;
    public IReadOnlyList<RecordedCell> Last => accepted.Values.ToArray();

    public Telemetry(IEnumerable<RecordedCell>? saved = null)
    {
        foreach (var cell in saved ?? [])
            if (cell.Value.IsValid) accepted[cell.Value.Part] = cell;
    }

    public void Invalidate(LinkState next, Failure reason)
    {
        state = next;
        features = null;
        error = reason;
        pendingZeros.Clear();
        live.Clear();
    }

    public void RememberCache(int percent, DateTimeOffset readAt)
    {
        // An offline property has no measurement timestamp. Only display it as an unverified cache.
        if (percent is >= 0 and <= 100 && accepted.Count == 0)
            accepted[Cell.Main] = new(new(Cell.Main, percent, null, Origin.Windows, readAt, null), null);
    }

    public bool Apply(Observation report, DateTimeOffset now, int? systemPercent = null)
    {
        if (report.Error != Failure.None || report.State != LinkState.Online)
        {
            Invalidate(report.State, report.Error);
            return false;
        }
        if (!report.HasValidCells(now) ||
            accepted.Count + report.Cells.Count(c => !accepted.ContainsKey(c.Part)) > Observation.MaxParts)
        {
            Invalidate(report.State, Failure.InvalidReport);
            return false;
        }

        bool changed = false;
        bool processed = false;
        bool shadowed = false;
        var aggregate = accepted.GetValueOrDefault(Cell.Main);
        foreach (var cell in report.Cells)
        {
            var last = accepted.GetValueOrDefault(cell.Part);
            if (last is not null && (cell.ReadAt < last.Value.ReadAt || cell.SampledAt < last.EvidenceAt)) continue;
            // A fallback to an unchanged Windows property must not undo a newer direct measurement,
            // even after restart or when a device temporarily stops exposing its GATT service.
            if (cell.Source == Origin.Windows && cell.Percent.HasValue && accepted.Values.Any(x =>
                    x.Value.Source == Origin.Gatt && x.SupersededWindowsPercent == cell.Percent &&
                    (last?.EvidenceAt == null || x.EvidenceAt >= last.EvidenceAt)))
            {
                shadowed = true;
                continue;
            }
            processed = true;
            var evidence = cell.SampledAt ?? cell.ReadAt;
            if (cell.Percent == 0 && last?.Value.Percent > 20 && cell.Charge != ChargeState.Charging)
            {
                if (!pendingZeros.TryGetValue(cell.Part, out var first) || evidence <= first)
                {
                    pendingZeros.TryAdd(cell.Part, evidence);
                    live.Remove(cell.Part);
                    continue;
                }
                if (cell.SampledAt == null) evidence = first;
            }
            pendingZeros.Remove(cell.Part);
            live.Add(cell.Part);
            if (cell.SampledAt is null && last?.Value.Source == cell.Source &&
                cell.Percent == last.Value.Percent && cell.Tier == last.Value.Tier && cell.Volts == last.Value.Volts &&
                cell.Charge == last.Value.Charge && cell.Power == last.Value.Power && last.EvidenceAt is not null)
                continue;
            // A Windows property has a first observation time but no sensor sampling timestamp.
            int? shadow = cell.Source != Origin.Gatt ? null : systemPercent ??
                (aggregate?.Value.Source == Origin.Windows ? aggregate.Value.Percent : last?.SupersededWindowsPercent);
            accepted[cell.Part] = new RecordedCell(cell, evidence, shadow);
            changed = true;
        }
        if (!processed)
        {
            if (shadowed && live.Count == 0) Invalidate(LinkState.Online, Failure.None);
            return false;
        }
        if (report.Cells.Any(c => c.Source == Origin.Gatt && c.Part != Cell.Main))
            live.Remove(Cell.Main);
        if (report.Cells.Any(c => c.Source == Origin.Windows))
            live.RemoveWhere(part => part != Cell.Main && accepted[part].Value.Source == Origin.Gatt);
        if (changed) features = report.Features;
        state = LinkState.Online;
        error = HasPendingZero && live.Count == 0 ? Failure.Pending : Failure.None;
        return changed;
    }

    public ChannelView View(Endpoint endpoint, bool paused, DateTimeOffset now)
    {
        var maxAge = endpoint.Kind == DeviceKind.Keyboard ? TimeSpan.FromMinutes(35) : TimeSpan.FromMinutes(10);
        var current = paused || state != LinkState.Online || error != Failure.None
            ? [] : accepted.Values.Where(x => live.Contains(x.Value.Part) && x.IsFresh(now, maxAge)).ToArray();
        return new(endpoint, state, error, Last, current, paused, Features: current.Length > 0 ? features : null);
    }
}
