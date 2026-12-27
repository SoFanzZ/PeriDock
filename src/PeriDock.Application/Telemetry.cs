using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed record RecordedCell(Cell Value, DateTimeOffset? EvidenceAt, int? SupersededWindowsPercent = null)
{
    // An overlay belongs to this session only. It must never refresh the gauge,
    // leak into stored samples, or imply a time for an unchanged OS property.
    [System.Text.Json.Serialization.JsonIgnore]
    internal DateTimeOffset? PowerObservedAt { get; init; }

    // A short charge or loss of discharge confirmation can occur entirely
    // between two UI renders, without a new gauge reading.
    [System.Text.Json.Serialization.JsonIgnore]
    internal DateTimeOffset? LastDischargeBreak { get; init; }

    // Kept only in the live session. The dispatcher may never see the
    // intervening fault, absent component or change of discharge phase.
    [System.Text.Json.Serialization.JsonIgnore]
    internal long HistoryRun { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool AwaitingDischargeSample => LastDischargeBreak > Value.SampledAt &&
        Value.Charge is ChargeState.Discharging or ChargeState.NotCharging;

    public bool IsFresh(DateTimeOffset now, TimeSpan maxAge) =>
        Value.ReadAt <= now && EvidenceAt is { } when && when <= now && now - when <= maxAge;
}

// Session-only information. A stopped trial is never silently re-authorized.
public enum PreviewStop { None, Pause, ScreenLock, Sleep, Watcher, Connection, InvalidReport }
public enum ReadingMode { Manual, Automatic, Remembered, Disabled, Protected }

public sealed record ChannelView(Endpoint Device, LinkState State, Failure Error, IReadOnlyList<RecordedCell> Last,
    IReadOnlyList<RecordedCell> Current, bool Paused, bool PreviewEnabled = false, DeviceFeatures? Features = null,
    Capability Capabilities = Capability.None)
{
    public bool BusReleased { get; init; }
    public bool AdapterConflict { get; init; }
    public Failure DirectReadError { get; init; }
    public PreviewStop InterruptedBy { get; init; }
    public ReadingMode ReadingMode { get; init; }
    public bool CanRememberReading { get; init; }
    public bool AutomaticCandidate { get; init; }
    // A remembered endpoint can outlive its USB connection. A present receiver
    // may in turn report an offline child, so this is independent of State.
    public bool Discovered { get; init; } = true;
    public bool ReceiverReportsOffline { get; init; }
    public bool WaitingAfterCharge { get; init; }
    public bool WaitingForWindowsLevel { get; init; }
    // Only the monitor can vouch for first-owner continuity. Never infer it
    // from a repeated model name, or persist it across receiver sessions.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ResolvedPlaceholder { get; internal init; }
    public bool ChargeStartedAtTarget { get; init; }
    public int EnabledSlots { get; init; }
    internal long PreviewSession { get; init; }
    internal long Handoff { get; init; }
    // A sibling's change invalidates combined picker actions but not this transport.
    internal long TransportSession { get; init; }
    // No persistent identifier. A removal, even followed immediately by a
    // reconnect on the same path, invalidates an in-progress user action.
    public bool SameConnection(ChannelView other) =>
        Device.Key == other.Device.Key && PreviewSession == other.PreviewSession;
    public DateTimeOffset? LastSuccess => Last.Count switch
    {
        0 => null, 1 => Last[0].EvidenceAt, _ => Last.Select(x => x.EvidenceAt).Max()
    };
    public bool CanUseReadings => ReadingPolicy.IsLive(this);
    public RecordedCell? DisplayReading => ReadingPolicy.Select(this);
    public int? Percent => DisplayReading?.Value.Percent;

    // History views may be built from a frame captured before a dispatcher delay.
    // An OS property and a live but non-numeric reading cannot anchor a trend.
    public bool IsMeasuredAt(RecordedCell sample, DateTimeOffset now) =>
        sample.Value is { Source: not Origin.Windows, Percent: not null, SampledAt: not null } &&
        ReadingPolicy.FreshAt(this, sample, now) && Current.Contains(sample);

    public bool Stale => !Paused && !WaitingAfterCharge && State == LinkState.Online && Error == Failure.None &&
        Last.Count > 0 && Current.Count == 0;
}

/// <summary>Only touched by the monitor under its state lock. Failed samples never overwrite accepted data.</summary>
public sealed class Telemetry
{
    // Elapsed time is process-local and never serialized. Keep one counter per accepted battery part,
    // including across a reconnect that repeats the same Windows property.
    private readonly TimeProvider clock;
    private readonly Dictionary<string, EvidenceAge> ages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RecordedCell> accepted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> pendingZeros = new(StringComparer.Ordinal);
    private Dictionary<string, DateTimeOffset>? absent;
    private Dictionary<string, BatteryStatusUpdate>? status;
    // A 2A19 gauge has no power bits. It can supersede a percentage, but
    // cannot end the charging interval established by an earlier 2BED.
    private readonly record struct GattPhase(DateTimeOffset At, bool Charging, DateTimeOffset? DischargeBreak);
    private Dictionary<string, GattPhase>? gattPhases;
    private Dictionary<string, DateTimeOffset>? waitingAfterCharge;
    private bool waitingWindows;
    // A sibling's notification resets the ordinary poll delay. Keep the
    // one-shot request separate so an active right ear cannot starve the left.
    private bool postChargeRead;
    internal bool NeedsPostChargeRead => postChargeRead && (waitingWindows || waitingAfterCharge is { Count: > 0 });
    internal void StartingRead() => postChargeRead = false;
    private DateTimeOffset? lastGattSnapshot;
    private HashSet<string>? sampledBeforeSnapshotEnd;
    private (int Level, long Since, int Candidates)? settling;
    // Count only candidates in this wake sequence. Prior sleep/disconnection
    // errors affect normal polling backoff, never the two short confirmations.
    internal bool NeedsWakeConfirmation => settling is { Candidates: <= 2 };
    internal bool HasAbsentParts => absent is { Count: > 0 };
    internal bool MultipleParts => accepted.Count > 1 || HasAbsentParts;
    internal bool HasPendingZero => pendingZeros.Count != 0;
    internal bool HasLiveEvidence => live.Count != 0;
    internal bool HasLiveBroadcast => live.Count > 0 && live.All(part => accepted[part].Value.Source == Origin.BluetoothAdvert);
    private readonly HashSet<string> live = new(StringComparer.Ordinal);
    private LinkState state;
    private DeviceFeatures? features;
    private Failure error = Failure.Unavailable;
    internal Failure Error => error;
    private IReadOnlyList<RecordedCell>? snapshot;
    // Captures are shared by the UI, settings writer and reminders. Never
    // mutate a published collection. Liveness is recalculated on every view.
    public IReadOnlyList<RecordedCell> Last => snapshot ??=
        accepted.Count == 0 ? [] : Array.AsReadOnly(accepted.Values.ToArray());

    private void Remember(RecordedCell sample)
    {
        accepted[sample.Value.Part] = sample;
        snapshot = null;
    }

    public Telemetry(IEnumerable<RecordedCell>? saved = null, TimeProvider? time = null)
    {
        clock = time ?? TimeProvider.System;
        foreach (var cell in saved ?? [])
            if (cell.Value.IsValid) Remember(cell);
    }

    public void Invalidate(LinkState next, Failure reason) => ClearReadings(next, reason, false);

    private void ClearReadings(LinkState next, Failure reason, bool sameSession)
    {
        settling = null;
        // A failed poll cannot cancel an unplug, a removal or a completed
        // snapshot. Older notifications can still arrive on this subscription.
        if (!sameSession)
        {
            waitingAfterCharge = null;
            waitingWindows = false;
            gattPhases = null;
            if (next != LinkState.Online)
            {
                absent = null;
                lastGattSnapshot = null;
                sampledBeforeSnapshotEnd?.Clear();
            }
        }
        state = next;
        features = null;
        error = reason;
        pendingZeros.Clear();
        status = null;
        postChargeRead = false;
        live.Clear();
    }

    private void RecordGattPhase(string part, DateTimeOffset at, ChargeState charge, PowerSource power)
    {
        gattPhases ??= new(StringComparer.Ordinal);
        var prior = gattPhases.GetValueOrDefault(part);
        bool unknown = charge == ChargeState.Unknown && power != PowerSource.External;
        bool charging = charge is ChargeState.Charging or ChargeState.Full ||
            charge == ChargeState.Unknown && power == PowerSource.External;
        bool interrupted = BatteryHistory.StateOf(charge, power) != Phase.Discharging;
        gattPhases[part] = unknown && prior.At != default
            ? prior with { DischargeBreak = at }
            : new(at, charging, interrupted ? at : prior.DischargeBreak);
    }

    private DateTimeOffset? DischargeBreak(string part, DateTimeOffset now) =>
        gattPhases?.GetValueOrDefault(part).DischargeBreak is { } at && at <= now ? at : null;

    // A delayed charge may precede a newer level-only push or an inconclusive
    // status. Only the last confirmed phase can bound that interval. Never
    // overlay an old flag, revive an absent part or change the poll schedule.
    private void RememberEarlierCharge(string part, DateTimeOffset at, ChargeState charge, DateTimeOffset now)
    {
        if (charge is not (ChargeState.Charging or ChargeState.Full) || !live.Contains(part) ||
            accepted[part] is not { Value.Source: Origin.Gatt, EvidenceAt: { } level } sample ||
            level > now || gattPhases == null || !gattPhases.TryGetValue(part, out var phase) ||
            phase.At >= at || waitingAfterCharge?.ContainsKey(part) == true) return;
        if (status?.GetValueOrDefault(part) is { } overlay && overlay.ObservedAt >= level && overlay.ObservedAt <= now)
        {
            if (at >= overlay.ObservedAt || overlay.Charge != ChargeState.Unknown || overlay.Power == PowerSource.External)
                return;
        }
        else if (at >= level || sample.Value.Charge != ChargeState.Unknown) return;
        gattPhases[part] = new(at, true, phase.DischargeBreak ?? at);
    }

    // 2BED may omit the percentage. Overlay its power state only on a live
    // measurement of this component in this session. Do not mutate Last, the
    // age counter or the stored reading just because a charger was connected.
    internal bool ApplyStatus(BatteryStatusUpdate change, DateTimeOffset now)
    {
        if (accepted.GetValueOrDefault(change.Part) is not { Value.Source: Origin.Gatt, EvidenceAt: { } evidence } ||
            change.ObservedAt > now) return false;
        if (change.ObservedAt < evidence || status?.GetValueOrDefault(change.Part) is { } previous &&
            previous.ObservedAt <= now && previous.ObservedAt > change.ObservedAt)
        {
            RememberEarlierCharge(change.Part, change.ObservedAt, change.Charge, now);
            return false;
        }
        bool available = live.Contains(change.Part);
        GattPhase phase = default;
        bool tracked = gattPhases != null && gattPhases.TryGetValue(change.Part, out phase);
        if (!available && !tracked || phase.At <= now && phase.At > change.ObservedAt) return false;
        // A status-only unplug is not a new level. Retain the original sample
        // for history, but never notify or display it as the post-charge level.
        // Repeated state reports cannot keep moving the fence or force polling.
        if (change.Charge is ChargeState.Discharging or ChargeState.NotCharging && phase.Charging)
        {
            waitingAfterCharge ??= new(StringComparer.Ordinal);
            postChargeRead |= !waitingAfterCharge.ContainsKey(change.Part);
            waitingAfterCharge[change.Part] = change.ObservedAt;
        }
        RecordGattPhase(change.Part, change.ObservedAt, change.Charge, change.Power);
        // A failed poll hid the gauge but did not cancel the subscription.
        // The unplug above still fences out delayed pre-unplug measurements.
        if (!available) return false;
        (status ??= new(StringComparer.Ordinal))[change.Part] = change;
        return true;
    }

    internal bool CanContinueCharge(string part) => live.Contains(part) &&
        (status?.GetValueOrDefault(part)?.Charge ?? accepted[part].Value.Charge)
            is ChargeState.Charging or ChargeState.Full or ChargeState.Unknown;

    public void RememberCache(int percent, DateTimeOffset readAt)
    {
        // Keep the unverified value for reconnect comparisons only. It has no measurement timestamp.
        if (percent is >= 0 and <= 100 && (accepted.Count == 0 || (accepted.Count == 1 &&
            accepted.GetValueOrDefault(Cell.Main) is { EvidenceAt: null, Value.Source: Origin.Windows } previous &&
            previous.Value.Percent != percent)))
            Remember(new(new(Cell.Main, percent, null, Origin.Windows, readAt, null), null));
    }

    // Check the sensor time before a delayed event can win a poll race or
    // reset the read deadline. An explicit withdrawal wins a same-time tie.
    private bool Superseded(string part, DateTimeOffset at, DateTimeOffset now, bool withdrawal = false) =>
        lastGattSnapshot is { } snapshot && snapshot <= now && at < snapshot && !live.Contains(part) &&
            sampledBeforeSnapshotEnd?.Contains(part) != true ||
        accepted.GetValueOrDefault(part)?.EvidenceAt is { } seen && seen <= now && seen > at ||
        waitingAfterCharge != null && waitingAfterCharge.TryGetValue(part, out var stopped) && stopped <= now &&
            (stopped > at || !withdrawal && stopped == at) ||
        absent != null && absent.TryGetValue(part, out var removed) && removed <= now && removed >= at ||
        pendingZeros.TryGetValue(part, out var zero) && zero <= now && zero > at;

    internal bool SupersededNotification(Observation report, DateTimeOffset now)
    {
        if (report is not { State: LinkState.Online, Error: Failure.None, IsSnapshot: false }) return false;
        if (NotificationBuffer.SingleEvent(report) && report.Absent.Count == 0)
        {
            if (report is { Status: { Part: not null } change, Cells: [] } &&
                status?.GetValueOrDefault(change.Part) == change && change.ObservedAt <= now) return true;
            if (report is { Status: null, Cells: [{ Part: not null } repeated] } && repeated.ReadAt <= now &&
                live.Contains(repeated.Part) && NotificationBuffer.SameMeasurement(accepted[repeated.Part].Value, repeated))
                return true;
        }
        if (report is { Cells: [], Absent: [{ Part: not null } missing] })
            return Superseded(missing.Part, missing.ObservedAt, now, withdrawal: true);
        if (report is not { Cells: [{ Source: Origin.Gatt, Part: not null, SampledAt: { } whenSeen } cell], Absent: [] } ||
            !Superseded(cell.Part, whenSeen, now)) return false;
        if (cell.Charge is ChargeState.Charging or ChargeState.Full && report.IsValidUpdate(now))
            RememberEarlierCharge(cell.Part, whenSeen, cell.Charge, now);
        return true;
    }

    // Removal only affects this connection. A delayed value from before the removal
    // cannot fill that part again. Never wake a Windows aggregate behind the missing part.
    private bool Withdraw(AbsentBattery part, DateTimeOffset now)
    {
        var last = accepted.GetValueOrDefault(part.Part);
        if (last is { Value.Source: not (Origin.Gatt or Origin.Windows or Origin.BluetoothAdvert) } ||
            Superseded(part.Part, part.ObservedAt, now, withdrawal: true)) return false;
        absent ??= new(StringComparer.Ordinal);
        if (absent.Count >= Observation.MaxParts && !absent.ContainsKey(part.Part)) return false;
        absent[part.Part] = part.ObservedAt;
        waitingAfterCharge?.Remove(part.Part);
        gattPhases?.Remove(part.Part);
        status?.Remove(part.Part);
        live.Remove(part.Part);
        if (pendingZeros.GetValueOrDefault(part.Part) <= part.ObservedAt) pendingZeros.Remove(part.Part);
        if (accepted.GetValueOrDefault(Cell.Main)?.Value.Source == Origin.Windows)
            live.Remove(Cell.Main);
        // The BAS part name may differ from the broadcast name. The radio
        // cannot supply older siblings after an explicit withdrawal.
        live.RemoveWhere(p => accepted[p].Value.Source == Origin.BluetoothAdvert &&
            accepted[p].EvidenceAt <= part.ObservedAt);
        return true;
    }

    public bool Apply(Observation report, DateTimeOffset now, int? systemPercent = null, int? offlineLevel = null)
    {
        if (report.Status is { } change)
        {
            if (report.IsValidUpdate(now)) ApplyStatus(change, now);
            return false;
        }
        if (report.Error != Failure.None || report.State != LinkState.Online)
        {
            ClearReadings(report.State, report.Error,
                sameSession: report.State != LinkState.Offline && report.Error != Failure.Disconnected);
            return false;
        }
        if (!report.IsValidUpdate(now) ||
            accepted.Count + report.Cells.Count(c => !accepted.ContainsKey(c.Part)) > Observation.MaxParts)
        {
            ClearReadings(report.State, Failure.InvalidReport, sameSession: true);
            return false;
        }

        if (offlineLevel.HasValue && report.Cells is [{ Source: Origin.Windows, Percent: int value }] &&
            value == offlineLevel)
        {
            RememberCache(value, now);
            ClearReadings(LinkState.Online, Failure.Cached, sameSession: true);
            return false;
        }

        if (report.ConfirmAfterWake)
        {
            if (report.Cells is not [{ Part: Cell.Main, Source: Origin.VendorHid, Percent: int candidate }])
            {
                Invalidate(report.State, Failure.InvalidReport);
                return false;
            }
            if (!ReadyAfterWake(candidate)) return false;
        }
        settling = null;
        bool changed = false;
        bool processed = false;
        foreach (var part in report.Absent) processed |= Withdraw(part, now);
        bool shadowed = false;
        var aggregate = accepted.GetValueOrDefault(Cell.Main);
        foreach (var cell in report.Cells)
        {
            if ((HasAbsentParts || waitingAfterCharge?.Count > 0) &&
                cell.Source is Origin.Windows or Origin.BluetoothAdvert) continue;
            if (cell.Source == Origin.Gatt)
            {
                if (Superseded(cell.Part, cell.SampledAt ?? cell.ReadAt, now))
                {
                    RememberEarlierCharge(cell.Part, cell.SampledAt ?? cell.ReadAt, cell.Charge, now);
                    continue;
                }
                absent?.Remove(cell.Part);
            }
            var last = accepted.GetValueOrDefault(cell.Part);
            // A local clock correction can put persisted evidence in the future. It cannot block a
            // newly measured level. An unchanged system property still keeps its original evidence.
            if (last is not null && last.Value.ReadAt <= now)
            {
                // A delayed callback can arrive while a later measurement of
                // this ear is already available but its sibling is still reading.
                bool newerGatt = cell.Source == Origin.Gatt && last.Value.Source == Origin.Gatt &&
                    cell.SampledAt > last.EvidenceAt;
                if (!newerGatt && (cell.ReadAt < last.Value.ReadAt || cell.SampledAt < last.EvidenceAt)) continue;
            }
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
            waitingAfterCharge?.Remove(cell.Part);
            var evidence = cell.SampledAt ?? cell.ReadAt;
            if (status?.GetValueOrDefault(cell.Part) is { } power &&
                (power.ObservedAt < evidence || power.ObservedAt > now ||
                    cell.Source != Origin.Gatt || last?.Value.Source != Origin.Gatt))
                status.Remove(cell.Part);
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
            bool wasLive = !live.Add(cell.Part);
            bool switched = cell.Source == Origin.Windows && offlineLevel.HasValue && cell.Percent != offlineLevel;
            // The system exposes two independent properties and no measurement
            // timestamp. Preserve the original charging evidence across retries
            // and restarts. A different level or a direct sample can confirm it.
            // At the upper bound a completed charge cannot raise the gauge.
            bool capacityChanged = cell.Gauge?.ChangedCapacity(last?.Value.Gauge) == true;
            if (!switched && !capacityChanged && cell is { Source: Origin.Windows, Percent: < 100 } &&
                last is { Value: { Source: Origin.Windows, Charge: ChargeState.Charging }, EvidenceAt: { } seen } &&
                cell.Percent == last.Value.Percent && cell.Charge != ChargeState.Charging)
            {
                if (cell.Charge == ChargeState.Unknown && !waitingWindows)
                {
                    // A temporarily missing bit cannot end a charge. Show
                    // unknown without losing the last confirmed power state.
                    (status ??= new(StringComparer.Ordinal))[cell.Part] =
                        new(cell.Part, evidence, ChargeState.Unknown, cell.Power);
                    if (seen <= now) ages.TryAdd(cell.Part, new(clock.GetTimestamp(), now - seen));
                    continue;
                }
                postChargeRead |= !waitingWindows;
                waitingWindows = true;
                continue;
            }
            waitingWindows = false;
            if (!switched && !capacityChanged && cell.SampledAt is null && last?.Value.Source == cell.Source &&
                cell.Percent == last.Value.Percent && cell.Tier == last.Value.Tier && cell.Volts == last.Value.Volts &&
                cell.Steps == last.Value.Steps && cell.ChargeOnly == last.Value.ChargeOnly &&
                last.EvidenceAt is { } firstSeen &&
                (cell.Source == Origin.Windows || cell.Charge == last.Value.Charge && cell.Power == last.Value.Power))
            {
                // A charger state is independent of the age of an unchanged system
                // percentage. Update the mark without extending the evidence clock.
                bool powerChanged = cell.Charge != last.Value.Charge || cell.Power != last.Value.Power;
                if (powerChanged || cell.Gauge != last.Value.Gauge)
                {
                    Remember(last with
                    {
                        Value = last.Value with
                        {
                            Charge = cell.Charge, Power = cell.Power, Gauge = cell.Gauge,
                            ReadAt = cell.Gauge == last.Value.Gauge ? last.Value.ReadAt : cell.ReadAt
                        }
                    });
                    // A new comparison baseline is session-only. Its presence
                    // alone cannot justify a settings write or a new sample.
                    changed |= powerChanged;
                }
                if (firstSeen > now) live.Remove(cell.Part);
                else ages.TryAdd(cell.Part, new(clock.GetTimestamp(), now - firstSeen));
                continue;
            }
            // A Windows property has a first observation time but no sensor sampling timestamp.
            int? shadow = cell.Source != Origin.Gatt ? null : systemPercent ??
                (aggregate?.Value.Source == Origin.Windows ? aggregate.Value.Percent : last?.SupersededWindowsPercent);
            if (last?.EvidenceAt != evidence || !ages.ContainsKey(cell.Part))
                ages[cell.Part] = new(clock.GetTimestamp(), now - evidence);
            if (cell.Source != Origin.Gatt) gattPhases?.Remove(cell.Part);
            else if (status?.GetValueOrDefault(cell.Part) is not { } overlay || overlay.ObservedAt < evidence)
                RecordGattPhase(cell.Part, evidence, cell.Charge, cell.Power);
            long run = last?.HistoryRun ?? 0;
            if (last != null && (!wasLive || cell.Source != last.Value.Source ||
                BatteryHistory.StateOf(cell) != BatteryHistory.StateOf(last.Value))) run++;
            Remember(new(cell, evidence, shadow)
            {
                HistoryRun = run,
                LastDischargeBreak = DischargeBreak(cell.Part, now)
            });
            changed = true;
        }
        if (!processed)
        {
            if (shadowed && live.Count == 0) Invalidate(LinkState.Online, Failure.None);
            return false;
        }
        if (report.IsSnapshot) RetireMissing(report, now);
        if (report.Cells.Any(c => c.Source == Origin.Gatt && c.Part != Cell.Main))
            live.Remove(Cell.Main);
        if (report.Cells.Any(c => c.Source == Origin.Windows))
            live.RemoveWhere(part => part != Cell.Main && accepted[part].Value.Source is Origin.Gatt or Origin.BluetoothAdvert);
        // A standard service push can arrive between advertisements. Do not
        // combine a fresh direct measurement with old broadcast siblings.
        if (report.Cells.Any(c => c.Source == Origin.Gatt))
            live.RemoveWhere(part => accepted[part].Value.Source == Origin.BluetoothAdvert);
        if (changed) features = report.Features;
        state = LinkState.Online;
        error = LiveError;
        return changed;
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

    // Only the current route can confirm a sample. Do not use a persisted level or
    // a different device with the same PID. Never delay a worker or retain its handle.
    private bool ReadyAfterWake(int candidate)
    {
        if (live.Contains(Cell.Main) && accepted[Cell.Main].Value is
            { Source: Origin.VendorHid, Percent: int previous } && Math.Abs(previous - candidate) <= 5)
            return true;
        long now = clock.GetTimestamp();
        if (settling is { } pending && Math.Abs(candidate - pending.Level) <= 5)
        {
            var elapsed = clock.GetElapsedTime(pending.Since, now);
            if (elapsed < TimeSpan.FromSeconds(6)) return false;
            if (elapsed < TimeSpan.FromMinutes(2)) return true;
        }
        int candidates = Math.Min((settling?.Candidates ?? 0) + 1, 3);
        Invalidate(LinkState.Online, Failure.Pending);
        settling = (candidate, now, candidates);
        return false;
    }

    internal bool NeedsDirectRead(Endpoint endpoint, DateTimeOffset now)
    {
        foreach (var sample in accepted.Values)
            if (sample.Value.Source == Origin.Gatt) return true;
        return state == LinkState.Online && error == Failure.None && accepted.Count != 0 &&
            Current(endpoint, now).Count == 0;
    }

    private bool StillFresh(RecordedCell item, DateTimeOffset now, long timestamp, TimeSpan maxAge)
    {
        if (item.EvidenceAt is not { } observed || !ages.TryGetValue(item.Value.Part, out var age) || age.Expired)
            return false;
        var checkedAge = age.Check(clock, timestamp, now - observed, maxAge);
        if (!checkedAge.Expired) return item.IsFresh(now, maxAge);
        // Retain the historical value. Repeating a Windows percentage or
        // overlaying a charge bit must not undo an observed expiration.
        ages[item.Value.Part] = checkedAge;
        return false;
    }

    private IReadOnlyList<RecordedCell> Current(Endpoint endpoint, DateTimeOffset now)
    {
        if (state != LinkState.Online || error != Failure.None || live.Count == 0 || waitingWindows) return [];
        var timestamp = clock.GetTimestamp();
        var last = Last;
        List<RecordedCell>? subset = null;
        for (int i = 0; i < last.Count; i++)
        {
            var item = last[i];
            var maxAge = ReadingPolicy.MaxAge(endpoint.Kind, item.Value.Source);
            if (live.Contains(item.Value.Part) && waitingAfterCharge?.ContainsKey(item.Value.Part) != true &&
                StillFresh(item, now, timestamp, maxAge))
            {
                if (status?.GetValueOrDefault(item.Value.Part) is { } change && change.ObservedAt <= now &&
                    change.ObservedAt >= item.EvidenceAt)
                {
                    if (subset == null)
                    {
                        subset = new(last.Count);
                        for (int j = 0; j < i; j++) subset.Add(last[j]);
                    }
                    item = item with
                    {
                        Value = item.Value with { Charge = change.Charge, Power = change.Power },
                        PowerObservedAt = change.ObservedAt,
                        LastDischargeBreak = DischargeBreak(item.Value.Part, now)
                    };
                }
                subset?.Add(item);
                continue;
            }
            // Only a partial multi-battery view needs its own collection.
            if (last.Count == 1) return [];
            if (subset != null) continue;
            subset = new(last.Count - 1);
            for (int j = 0; j < i; j++) subset.Add(last[j]);
        }
        return subset == null ? last : subset.AsReadOnly();
    }

    public ChannelView View(Endpoint endpoint, bool paused, DateTimeOffset now)
    {
        var current = paused ? [] : Current(endpoint, now);
        bool waiting = !paused && current.Count == 0 && state == LinkState.Online && error == Failure.None &&
            (waitingWindows || waitingAfterCharge is { Count: > 0 } && waitingAfterCharge.Keys.Any(live.Contains));
        return new(endpoint, state, error, Last, current, paused, Features: current.Count > 0 ? features : null)
        {
            WaitingAfterCharge = waiting,
            WaitingForWindowsLevel = waiting && waitingWindows
        };
    }
}
