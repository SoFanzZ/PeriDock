using PeriDock.Core;

namespace PeriDock.Application;

public sealed record RecordedCell(Cell Value, DateTimeOffset? EvidenceAt, int? SupersededWindowsPercent = null)
{
    public bool IsFresh(DateTimeOffset now, TimeSpan maxAge) =>
        Value.ReadAt <= now && EvidenceAt is { } when && when <= now && now - when <= maxAge;
}

public sealed record ChannelView(Endpoint Device, LinkState State, Failure Error, IReadOnlyList<RecordedCell> Last,
    IReadOnlyList<RecordedCell> Current, bool Paused, bool PreviewEnabled = false, DeviceFeatures? Features = null,
    Capability Capabilities = Capability.None)
{
    public bool BusReleased { get; init; }
    public DateTimeOffset? LastSuccess => Last.Select(x => x.EvidenceAt).Max();
    public int? Percent => Current.Select(c => c.Value.Percent).Min();
    public bool Stale => !Paused && State == LinkState.Online && Error == Failure.None && Last.Count > 0 && Current.Count == 0;
}

/// <summary>Only touched by the monitor under its state lock. Failed samples never overwrite accepted data.</summary>
public sealed class Telemetry
{
    // Elapsed time is process-local and never serialized. Keep one counter per accepted battery part,
    // including across a reconnect that repeats the same Windows property.
    private readonly TimeProvider clock;
    private readonly Dictionary<string, (long Start, TimeSpan InitialAge)> ages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RecordedCell> accepted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> pendingZeros = new(StringComparer.Ordinal);
    internal bool MultipleParts => accepted.Count > 1;
    internal bool HasPendingZero => pendingZeros.Count != 0;
    private readonly HashSet<string> live = new(StringComparer.Ordinal);
    private LinkState state;
    private DeviceFeatures? features;
    private Failure error = Failure.Unavailable;
    public IReadOnlyList<RecordedCell> Last => accepted.Values.ToArray();

    public Telemetry(IEnumerable<RecordedCell>? saved = null, TimeProvider? time = null)
    {
        clock = time ?? TimeProvider.System;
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
        // Keep the unverified value for reconnect comparisons only. It has no measurement timestamp.
        if (percent is >= 0 and <= 100 && (accepted.Count == 0 || (accepted.Count == 1 &&
            accepted.GetValueOrDefault(Cell.Main) is { EvidenceAt: null, Value.Source: Origin.Windows } previous &&
            previous.Value.Percent != percent)))
            accepted[Cell.Main] = new(new(Cell.Main, percent, null, Origin.Windows, readAt, null), null);
    }

    public bool Apply(Observation report, DateTimeOffset now, int? systemPercent = null, int? offlineLevel = null)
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

        if (offlineLevel.HasValue && report.Cells is [{ Source: Origin.Windows, Percent: int value }] &&
            value == offlineLevel)
        {
            RememberCache(value, now);
            Invalidate(LinkState.Online, Failure.Cached);
            return false;
        }

        bool changed = false;
        bool processed = false;
        bool shadowed = false;
        var aggregate = accepted.GetValueOrDefault(Cell.Main);
        foreach (var cell in report.Cells)
        {
            var last = accepted.GetValueOrDefault(cell.Part);
            // A local clock correction can put persisted evidence in the future. It cannot block a
            // newly measured level. An unchanged system property still keeps its original evidence.
            if (last is not null && last.Value.ReadAt <= now &&
                (cell.ReadAt < last.Value.ReadAt || cell.SampledAt < last.EvidenceAt)) continue;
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
                bool pending = pendingZeros.TryGetValue(cell.Part, out var first) && first <= now;
                if (!pending || evidence <= first)
                {
                    if (!pending) pendingZeros[cell.Part] = evidence;
                    live.Remove(cell.Part);
                    continue;
                }
                if (cell.SampledAt == null) evidence = first;
            }
            pendingZeros.Remove(cell.Part);
            live.Add(cell.Part);
            bool switched = cell.Source == Origin.Windows && offlineLevel.HasValue && cell.Percent != offlineLevel;
            if (!switched && cell.SampledAt is null && last?.Value.Source == cell.Source &&
                cell.Percent == last.Value.Percent && cell.Tier == last.Value.Tier && cell.Volts == last.Value.Volts &&
                cell.Charge == last.Value.Charge && cell.Power == last.Value.Power && last.EvidenceAt is { } firstSeen)
            {
                if (firstSeen > now) live.Remove(cell.Part);
                else ages.TryAdd(cell.Part, (clock.GetTimestamp(), now - firstSeen));
                continue;
            }
            // A Windows property has a first observation time but no sensor sampling timestamp.
            int? shadow = cell.Source != Origin.Gatt ? null : systemPercent ??
                (aggregate?.Value.Source == Origin.Windows ? aggregate.Value.Percent : last?.SupersededWindowsPercent);
            if (last?.EvidenceAt != evidence || !ages.ContainsKey(cell.Part))
                ages[cell.Part] = (clock.GetTimestamp(), now - evidence);
            accepted[cell.Part] = new RecordedCell(cell, evidence, shadow);
            changed = true;
        }
        if (!processed)
        {
            if (shadowed && live.Count == 0) Invalidate(LinkState.Online, Failure.None);
            return false;
        }
        if (report.IsSnapshot && (live.Count != 0 || pendingZeros.Count != 0))
        {
            // A full read can lose a part independently. Keep its last evidence for display only.
            // A one-part notification is a delta and must never retire a sibling.
            var through = report.Cells.Max(c => c.ReadAt);
            bool Missing(string part) => !report.Cells.Any(c => c.Part == part);
            live.RemoveWhere(part => accepted[part].Value.ReadAt <= through && Missing(part));
            foreach (var part in pendingZeros.Where(p => p.Value <= through && Missing(p.Key)).Select(p => p.Key).ToArray())
                pendingZeros.Remove(part);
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
        var timestamp = clock.GetTimestamp();
        var current = paused || state != LinkState.Online || error != Failure.None
            ? [] : accepted.Values.Where(x => live.Contains(x.Value.Part) && x.IsFresh(now, maxAge) &&
                ages.TryGetValue(x.Value.Part, out var age) &&
                clock.GetElapsedTime(age.Start, timestamp) <= maxAge - age.InitialAge).ToArray();
        return new(endpoint, state, error, Last, current, paused, Features: current.Length > 0 ? features : null);
    }
}
