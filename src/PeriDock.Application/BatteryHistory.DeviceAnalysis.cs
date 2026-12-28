using PeriDock.Core;

namespace PeriDock.Application;

// Observed endpoints only. An earlier start, time to full or gain while
// disconnected cannot be inferred from two separate charging sessions.
public sealed record ChargingSummary(long Start, long End, int Gain);

public sealed partial class BatteryHistory
{
    public static ChargingSummary? LastCharge(IReadOnlyList<HistoryPoint> points)
    {
        int end = points.Count - 1;
        while (end >= 0 && points[end].Phase != Phase.Charging) end--;
        if (end < 1 || points[end] is { Source: Origin.Windows } or { Percent: > 100 }) return null;
        int start = end;
        while (start > 0 && Connected(points[start - 1], points[start]))
        {
            // The latest run is suspect. Do not substitute an older, prettier one.
            if (points[start].Percent - points[start - 1].Percent is < 0 or > 20) return null;
            start--;
        }
        int gain = points[end].Percent - points[start].Percent;
        return gain > 0 ? new(points[start].Second, points[end].Second, gain) : null;
    }

    // A merged chart supplies the time of the last observed charge. It must
    // never supply a slope, current level, sample count or a segment duration.
    public HistoryAnalysis AnalyzeDeviceLive(DeviceCard card, RecordedCell? live, DateTimeOffset now,
        IReadOnlyList<HistoryPoint>? chart = null)
    {
        if (!card.Online || live == null || !card.Active.IsMeasuredAt(live, now))
            return Analyze(chart ?? [], null, now);
        if (!card.CanSplit) return AnalyzeLive(card.Device.Id, live, now, chart);

        var result = AnalyzeLive(card.Device.Id, live, now);
        if (result.Status is not (EstimateStatus.Empty or EstimateStatus.NoReading or
            EstimateStatus.Mismatch or EstimateStatus.NotDischarging))
        {
            var cell = live.Value;
            var active = history[Key(card.Device.Id, cell.Part)];
            // A receiver can keep delivering values while a cable is charging
            // the same cell. Cut the active run after the last conflicting phase.
            long start = result.Status switch
            {
                EstimateStatus.UntilFull => active[^1].Second - 90 * 60,
                // A coarse range may depend on a second or third discharge run.
                EstimateStatus.DischargeRange => now.ToUnixTimeSeconds() - DefaultDays * Day,
                _ => active[^1].Second - (long)result.ContinuousDischarge.TotalSeconds
            };
            start = Math.Max(start, Math.Max(visibleFrom, recordAfter.ToUnixTimeSeconds() + 1));
            start = Math.Max(start, cleared.GetValueOrDefault(card.Device.Id).ToUnixTimeSeconds() + 1);
            var position = PositionOf(new(cell.Part, cell.Position));
            if (position != BatteryPosition.Unspecified && UniqueSeries(card.Device.Id, position) == active)
            {
                long barrier = LastMeterConflict(card, active, position, start, Math.Min(visibleThrough, now.ToUnixTimeSeconds()));
                if (barrier >= start)
                    result = AnalyzeCore(active, cell, now, null, barrier + 1);
                else if (position == BatteryPosition.Main &&
                    result is { Status: EstimateStatus.Coarse, MinimumFall: 5, Drops: >= 3 } &&
                    ComparableWirelessRange(card, cell, active, start, now) is { } range)
                    result = result with { Status = EstimateStatus.DischargeRange, Range = range, Runs = 2, CrossMode = true };
            }
        }
        return chart == null ? result : result with { LastCharging = Analyze(chart, null, now).LastCharging };
    }

    // Use the same component rules as the chart. A BLE handle can change
    // between links, and even identical handles do not identify an earbud.
    private List<HistoryPoint>? UniqueSeries(string channel, BatteryPosition position)
    {
        List<HistoryPoint>? found = null;
        foreach (var (key, component) in components)
        {
            if (component.Channel != channel || PositionOf(component.Part) != position) continue;
            if (found != null) return null;
            found = history[key];
        }
        return found;
    }

    private long LastMeterConflict(DeviceCard card, List<HistoryPoint> active, BatteryPosition position, long start, long end)
    {
        var phase = active[^1].Phase;
        long barrier = start - 1;
        foreach (var peer in card.BoundConnections)
        {
            if (peer.Id == card.Device.Id || peer.Kind != card.Device.Kind ||
                UniqueSeries(peer.Id, position) is not { } points) continue;
            for (int i = points.Count - 1; i >= 0 && points[i].Second + SimultaneousSeconds > barrier; i--)
            {
                var point = points[i];
                if (point.Second > end || point.Second < visibleFrom) continue;
                int at = LowerBound(active, point.Second);
                // The plot omits conflicting simultaneous reports. An omitted
                // observation must not silently contribute to a forecast.
                int near = at < active.Count && active[at].Second - point.Second <= SimultaneousSeconds ? at :
                    at > 0 && point.Second - active[at - 1].Second <= SimultaneousSeconds ? at - 1 : -1;
                if (near >= 0 && active[near].Phase == phase && active[near].Second >= start)
                {
                    var anchor = active[near];
                    if (point.Source == Origin.BluetoothAdvert && anchor.Source != Origin.BluetoothAdvert) continue;
                    if (anchor.Percent != point.Percent || point.Phase != Phase.Unknown && point.Phase != phase)
                    {
                        barrier = Math.Max(barrier, Math.Max(point.Second, anchor.Second));
                        break;
                    }
                }
                if (point.Second <= barrier) continue;
                if (phase == Phase.Discharging ? point.Phase is not (Phase.Charging or Phase.External or Phase.Full)
                    : point.Phase != Phase.Discharging) continue;
                // A real recharge between two independent runs is expected.
                // Only cut off evidence that brackets or coincides with it.
                if (at < active.Count && (active[at].Phase != phase || active[at].Second != point.Second &&
                    (at == 0 || !Connected(active[at - 1], active[at])))) continue;
                barrier = point.Second;
                break;
            }
        }
        return barrier;
    }

    // Only a five-point gauge that already has its own qualified discharge
    // can lack corroboration. Neither a short run nor a few fresh samples
    // qualify, even when a bound connection has weeks of detailed history.
    private ForecastRange? ComparableWirelessRange(DeviceCard card, Cell live, List<HistoryPoint> active,
        long start, DateTimeOffset now)
    {
        if (card.BoundConnections.Count != 2 || card.Device.Kind is not (DeviceKind.Keyboard or DeviceKind.Mouse or DeviceKind.Gamepad) ||
            live.Percent is < 10 || live.Source is Origin.BluetoothAdvert or Origin.Windows ||
            !WirelessMeter(card.Device.Link)) return null;
        var peer = card.BoundConnections[0].Id == card.Device.Id ? card.BoundConnections[1] : card.BoundConnections[0];
        if (peer.Id == card.Device.Id || peer.Kind != card.Device.Kind || !WirelessMeter(peer.Link) ||
            peer.Link == card.Device.Link || peer.Discovered) return null;
        if (UniqueSeries(peer.Id, BatteryPosition.Main) is not { } other || other[^1].Second >= start) return null;

        long cutoff = Math.Max(visibleFrom, now.ToUnixTimeSeconds() - DefaultDays * Day);
        cutoff = Math.Max(cutoff, recordAfter.ToUnixTimeSeconds() + 1);
        cutoff = Math.Max(cutoff, cleared.GetValueOrDefault(peer.Id).ToUnixTimeSeconds() + 1);
        cutoff = Math.Max(cutoff, cleared.GetValueOrDefault(card.Device.Id).ToUnixTimeSeconds() + 1);
        // Do not overrule conflicting evidence from a prior run in this mode.
        if (cutoff > start || active[LowerBound(active, cutoff)].Second != start ||
            !TryFivePointRate(active, cutoff, live.Source, out double current) ||
            !TryFivePointRate(other, cutoff, live.Source, out double previous)) return null;
        double slow = Math.Min(current, previous), fast = Math.Max(current, previous);
        if (fast > 1.2 * slow) return null;
        double minimum = (active[^1].Percent - 5) / fast;
        double maximum = Math.Min(100, active[^1].Percent + 5) / slow;
        return maximum <= MaxDays * Day
            ? new(TimeSpan.FromSeconds(minimum), TimeSpan.FromSeconds(maximum)) : null;
    }

    private static bool WirelessMeter(LinkKind link) => link is LinkKind.Bluetooth or LinkKind.BluetoothLE or
        LinkKind.Receiver or LinkKind.NearLink or LinkKind.GamepadWireless;

    private static bool TryFivePointRate(List<HistoryPoint> points, long cutoff, Origin source, out double rate)
    {
        rate = 0;
        int first = LowerBound(points, cutoff);
        if (points.Count - first < 6) return false;
        var last = points[^1];
        long seconds = last.Second - points[first].Second;
        int drop = points[first].Percent - last.Percent;
        if (last.Source != source || last.Phase != Phase.Discharging || last.Percent % 5 != 0 ||
            seconds < 2 * 3600 || drop < 15) return false;
        for (int i = first + 1; i < points.Count; i++)
            if (!Connected(points[i - 1], points[i]) || points[i - 1].Percent - points[i].Percent is not (0 or 5))
                return false;
        rate = drop / (double)seconds;
        return StableCadence(points, points[first], rate, rate);
    }
}
