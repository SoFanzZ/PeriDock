using PeriDock.Core;

namespace PeriDock.Application.BatteryEngine;

// Session and monotonic-clock checks are applied by Telemetry before publishing
// Current. Consumers must still check the connection and their own purpose.
internal static class ReadingPolicy
{
    internal static TimeSpan MaxAge(DeviceKind kind, Origin source) => TimeSpan.FromMinutes(
        source == Origin.BluetoothAdvert ? 4 : kind == DeviceKind.Keyboard ? 35 : 10);

    // The slow radio query and normal freshness limit both occur at ten minutes.
    // Allow one desktop tick (30s) plus bounded I/O for presentation only. Never
    // move the evidence time or extend FreshAt for alerts, history or forecasting.
    internal static TimeSpan DisplayAge(Endpoint device, Origin source) =>
        source == Origin.VendorHid && device.Link == LinkKind.Receiver && PollPolicy.SlowRadioHeadset(device)
            ? MaxAge(device.Kind, source) + TimeSpan.FromSeconds(45) : MaxAge(device.Kind, source);

    internal static bool IsLive(ChannelView channel) => channel.Discovered && !channel.Paused &&
        !channel.BusReleased && channel.State == LinkState.Online && channel.Error == Failure.None;

    internal static bool HasEvidence(RecordedCell sample) =>
        sample.EvidenceAt is { } at && at != default && at <= sample.Value.ReadAt && sample.Value.IsValid &&
        (sample.PowerObservedAt == null || sample.PowerObservedAt >= at);

    internal static bool AvailableAt(RecordedCell sample, DateTimeOffset now) =>
        HasEvidence(sample) && sample.Value.ReadAt <= now && !(sample.PowerObservedAt > now);

    // A legitimate frame can expire in a queue. Only the original measurement
    // can satisfy this deadline. A later charger indication never extends it.
    internal static bool FreshAt(ChannelView channel, RecordedCell sample, DateTimeOffset now) =>
        IsLive(channel) && AvailableAt(sample, now) &&
        sample.IsFresh(now, MaxAge(channel.Device.Kind, sample.Value.Source));

    internal static bool CanTrackCharge(RecordedCell sample) => HasEvidence(sample) &&
        sample.Value is { Charge: ChargeState.Charging or ChargeState.Full, SampledAt: not null, Percent: not null };

    // The selected measurement, including charge, timestamp and component, travels as a unit.
    internal static RecordedCell? Select(ChannelView channel)
    {
        if (!IsLive(channel)) return null;
        RecordedCell? best = null;
        for (int i = 0; i < channel.Current.Count; i++)
        {
            var sample = channel.Current[i];
            if (!HasEvidence(sample)) continue;
            if (best == null || Prefer(sample.Value, best.Value)) best = sample;
        }
        return best;
    }

    // A power-only overlay is for display. Store only the original gauge and
    // phase for the same component and observation. Never manufacture a sample time.
    internal static Cell? ForHistory(ChannelView channel, RecordedCell sample, DateTimeOffset now)
    {
        if (channel.Device.FixedReceiverRoles || !FreshAt(channel, sample, now)) return null;
        var cell = sample.Value;
        if (sample.PowerObservedAt.HasValue)
        {
            var measured = channel.Last.FirstOrDefault(c => c.Value.Part == cell.Part &&
                c.EvidenceAt == sample.EvidenceAt && c.Value.SampledAt == cell.SampledAt &&
                c.Value.Source == cell.Source && c.Value.Percent == cell.Percent);
            if (measured == null || !FreshAt(channel, measured, now)) return null;
            cell = measured.Value;
        }
        return cell is { Source: not Origin.Windows, SampledAt: not null, Percent: not null } ? cell : null;
    }

    internal static bool CanForecast(RecordedCell sample, DateTimeOffset now) =>
        AvailableAt(sample, now) && !sample.AwaitingDischargeSample &&
        !(sample.PowerObservedAt.HasValue && sample.Value.Charge == ChargeState.Charging);

    // Equal percentages can arrive in a different order on consecutive BLE pushes.
    private static bool Prefer(Cell candidate, Cell current)
    {
        if (candidate.Percent != current.Percent)
            return (candidate.Percent ?? 101) < (current.Percent ?? 101);
        if (candidate.Percent == null) return false;
        static int PowerOrder(ChargeState state) => state switch
        {
            ChargeState.Discharging or ChargeState.NotCharging => 0,
            ChargeState.Unknown => 1,
            _ => 2
        };
        int power = PowerOrder(candidate.Charge).CompareTo(PowerOrder(current.Charge));
        if (power != 0) return power < 0;
        if (candidate.Position != current.Position) return candidate.Position < current.Position;
        return string.CompareOrdinal(candidate.Part, current.Part) < 0;
    }
}
