using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class Telemetry
{
    // Last is deliberately bounded even when a firmware update remaps every
    // BAS handle or a full set of gauges replaces a Windows aggregate. Plan
    // capacity before mutating anything. A push alone may never evict a peer.
    private bool CanFit(Observation report, out RecordedCell[]? retired)
    {
        retired = null;
        if (accepted.Count + report.Cells.Count <= Observation.MaxParts) return true;
        int excess = accepted.Count - Observation.MaxParts;
        foreach (var cell in report.Cells)
            if (!accepted.ContainsKey(cell.Part)) excess++;
        if (excess <= 0) return true;
        if (!report.IsSnapshot || report.Cells is not [{ Source: Origin.Gatt }, ..]) return false;
        retired = OlderParts(report, excess);
        return retired.Length == excess;
    }

    private RecordedCell[] OlderParts(Observation report, int excess)
    {
        // Never evict an entry when a delayed snapshot races a newer gauge,
        // charging event or explicit withdrawal. Keep evidence used by the
        // incoming parts, including the zero-confirmation baseline.
        var before = report.Cells.Min(c => c.SampledAt ?? c.ReadAt);
        foreach (var part in report.Absent) if (part.ObservedAt < before) before = part.ObservedAt;
        if (lastGattSnapshot >= before) return [];
        return accepted.Values.Where(item =>
        {
            var part = item.Value.Part;
            return item.Value.Source is Origin.Gatt or Origin.Windows or Origin.BluetoothAdvert &&
                item.Value.ReadAt < before && !(status?.GetValueOrDefault(part)?.ObservedAt >= before) &&
                !(waitingAfterCharge?.GetValueOrDefault(part) >= before) &&
                !(gattPhases?.GetValueOrDefault(part).At >= before) &&
                pendingZeros.GetValueOrDefault(part) < before && !(absent?.GetValueOrDefault(part) >= before) &&
                !report.Cells.Any(c => c.Part == part) && !report.Absent.Any(a => a.Part == part);
        }).OrderBy(item => item.Value.ReadAt).ThenBy(item => item.Value.Part, StringComparer.Ordinal)
            .Take(excess).ToArray();
    }

    // A silently dropped removal can leave a low battery live. On overflow
    // fail the incremental update, or reclaim entries fully superseded by
    // a newer snapshot. Its timestamp then fences out delayed callbacks.
    private bool PrepareWithdrawals(Observation report, DateTimeOffset now)
    {
        if (absent == null || absent.Count + report.Absent.Count <= Observation.MaxParts) return true;
        int excess = absent.Count - Observation.MaxParts;
        foreach (var item in report.Absent)
            if (!absent.ContainsKey(item.Part)) excess++;
        if (excess <= 0) return true;
        if (!report.IsSnapshot || report.ConfirmAfterWake) return false;
        var before = report.Absent.Min(item => item.ObservedAt);
        if (lastGattSnapshot >= before && lastGattSnapshot <= now) return false;
        foreach (var item in report.Absent)
            if (Superseded(item.Part, item.ObservedAt, now, withdrawal: true) ||
                accepted.GetValueOrDefault(item.Part) is { Value.Source: not (Origin.Gatt or Origin.Windows or Origin.BluetoothAdvert) })
                return false;
        var retired = absent.Where(pair => pair.Value < before &&
            !report.Absent.Any(a => a.Part == pair.Key) && !report.Cells.Any(c => c.Part == pair.Key))
            .OrderBy(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(excess).ToArray();
        if (retired.Length < excess) return false;
        foreach (var item in retired) absent.Remove(item.Key);
        return true;
    }

    private void MakeRoom(RecordedCell[] retired)
    {
        // Some parts may have lost a timestamp race or require a second
        // confirmation. Release only slots that were actually consumed.
        foreach (var item in retired)
        {
            if (accepted.Count <= Observation.MaxParts) break;
            var part = item.Value.Part;
            accepted.Remove(part);
            ages.Remove(part);
            snapshot = null;
        }
    }

    private Failure LiveError => live.Count != 0 ? Failure.None : HasPendingZero ? Failure.Pending :
        HasAbsentParts ? Failure.Unavailable : Failure.None;

    internal Failure? CompleteConcurrentSnapshot(Observation report, DateTimeOffset now, IReadOnlyDictionary<string, DateTimeOffset> pushed)
    {
        if (state != LinkState.Online || error is not (Failure.None or Failure.Pending or Failure.Unavailable))
            return null;
        RetireMissing(report, now, pushed);
        if (error == LiveError) return null;
        error = LiveError;
        return error;
    }

    // Call only with the original, validated full result. A missing part is
    // unavailable, not an explicit "absent" signal. Its earlier read stays in
    // Last but notifications sampled before this snapshot cannot revive it.
    private void RetireMissing(Observation report, DateTimeOffset now, IReadOnlyDictionary<string, DateTimeOffset>? pushed = null)
    {
        var through = report.Cells.Count == 0 ? DateTimeOffset.MinValue : report.Cells.Max(c => c.ReadAt);
        foreach (var item in report.Absent) if (item.ObservedAt > through) through = item.ObservedAt;
        if (report.Cells.All(c => c.Source == Origin.Gatt) &&
            (lastGattSnapshot == null || lastGattSnapshot > now || through >= lastGattSnapshot))
        {
            lastGattSnapshot = through;
            // A complete read fences off parts it omitted. An explicit reading or
            // withdrawal already has its own timestamp, often earlier than the last
            // sibling. Use that timestamp when a return notification arrives late.
            sampledBeforeSnapshotEnd?.Clear();
            foreach (var cell in report.Cells)
                if ((cell.SampledAt ?? cell.ReadAt) < through)
                    (sampledBeforeSnapshotEnd ??= new(StringComparer.Ordinal)).Add(cell.Part);
            foreach (var part in report.Absent)
                if (part.ObservedAt < through)
                    (sampledBeforeSnapshotEnd ??= new(StringComparer.Ordinal)).Add(part.Part);
        }
        bool Missing(string part) => pushed?.ContainsKey(part) != true &&
            !report.Cells.Any(c => c.Part == part) && !report.Absent.Any(a => a.Part == part);
        live.RemoveWhere(part => accepted[part].Value.ReadAt <= through && Missing(part));
        if (gattPhases != null)
            foreach (var part in gattPhases.Keys)
                if (!live.Contains(part) && Missing(part) && through >= gattPhases[part].At)
                    gattPhases.Remove(part);
        if (waitingAfterCharge != null)
            foreach (var part in waitingAfterCharge.Keys)
                if (!live.Contains(part) && Missing(part) && through > waitingAfterCharge[part])
                    waitingAfterCharge.Remove(part);
        if (status != null)
            foreach (var part in status.Keys)
                if (!live.Contains(part)) status.Remove(part);
        if (pendingZeros.Count == 0) return;
        foreach (var part in pendingZeros.Where(p => p.Value <= through && Missing(p.Key)).Select(p => p.Key).ToArray())
            pendingZeros.Remove(part);
    }
}
