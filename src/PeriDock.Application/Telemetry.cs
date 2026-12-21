using PeriDock.Core;

namespace PeriDock.Application;

public sealed record RecordedCell(Cell Value, DateTimeOffset? EvidenceAt)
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
    private readonly HashSet<string> pendingZeros = new(StringComparer.Ordinal);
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

    public bool Apply(Observation report, DateTimeOffset now)
    {
        if (report.Error != Failure.None || report.State != LinkState.Online)
        {
            Invalidate(report.State, report.Error);
            return false;
        }
        if (report.Cells.Count == 0 || report.Cells.Any(c => !c.IsValid || c.ReadAt > now) ||
            report.Cells.Select(c => c.Part).Distinct().Count() != report.Cells.Count)
        {
            Invalidate(report.State, Failure.InvalidReport);
            return false;
        }

        bool changed = false;
        bool pending = false;
        foreach (var cell in report.Cells)
        {
            var last = accepted.GetValueOrDefault(cell.Part);
            if (last is not null && (cell.ReadAt < last.Value.ReadAt || cell.SampledAt < last.EvidenceAt)) continue;
            if (cell.Percent == 0 && last?.Value.Percent > 20 && cell.Charge != ChargeState.Charging &&
                pendingZeros.Add(cell.Part))
            {
                pending = true;
                continue;
            }
            pendingZeros.Remove(cell.Part);
            live.Add(cell.Part);
            if (cell.SampledAt is null && last?.Value.Source == cell.Source &&
                cell.Percent == last.Value.Percent && cell.Tier == last.Value.Tier && cell.Volts == last.Value.Volts &&
                cell.Charge == last.Value.Charge && cell.Power == last.Value.Power && last.EvidenceAt is not null)
                continue;
            // A Windows property has a first observation time but no sensor sampling timestamp.
            accepted[cell.Part] = new RecordedCell(cell, cell.SampledAt ?? cell.ReadAt);
            changed = true;
        }
        if (report.Cells.Any(c => c.Source == Origin.Gatt && c.Part != Cell.Main))
            live.Remove(Cell.Main);
        if (report.Cells.Any(c => c.Source == Origin.Windows))
            live.RemoveWhere(part => part != Cell.Main && accepted[part].Value.Source == Origin.Gatt);
        if (changed) features = report.Features;
        state = LinkState.Online;
        error = pending ? Failure.Pending : Failure.None;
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
