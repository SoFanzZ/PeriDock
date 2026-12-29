using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class Telemetry
{
    // Preview only. A nearby radio never joins live or accepted, and can
    // neither confirm a charging transition nor provide a last-known level.
    private EarbudSignal? nearby;
    private EvidenceAge nearbyAge;
    internal EarbudSignal? UnverifiedPreview => nearby;
    internal void DiscardPreview() => nearby = null;

    private void RememberNearby(EarbudSignal preview, DateTimeOffset now)
    {
        if (preview.Cells is not { Count: > 0 and <= 3 } ||
            preview.Cells[0].SampledAt is not { } at || now < at || now - at > TimeSpan.FromSeconds(4) ||
            preview.Cells.Any(c => c is not { IsValid: true, Source: Origin.BluetoothAdvert, Percent: not null } ||
                c.ReadAt > now || c.SampledAt != at) ||
            preview.Cells.Select(c => c.Position).Distinct().Count() != preview.Cells.Count) return;
        nearbyAge = new(clock.GetTimestamp(), now - at);
        nearby = preview;
    }

    private EarbudSignal? NearbyPreview(Endpoint device, bool paused, DateTimeOffset now)
    {
        if (nearby == null) return null;
        if (!paused && error == Failure.Unavailable && state == LinkState.Online &&
            nearby.MayPreview(device) && nearby.Cells[0].SampledAt is { } at && at <= now &&
            !nearbyAge.Check(clock, clock.GetTimestamp(), now - at, TimeSpan.FromMinutes(2)).Expired)
            return nearby;
        return nearby = null;
    }
}

public sealed partial class DeviceMonitor
{
    private static TimeSpan PassiveEarbudInterval(Route route, Failure error, TimeSpan normal)
    {
        // Classic Bluetooth here only listens. Allow a second window on the
        // first miss, then back off normally. Never retry battery service
        // queries or bypass denied scan permissions to refresh an estimate.
        if (error != Failure.Unavailable || route.Device.Link != LinkKind.Bluetooth ||
            !IEarbudBatterySource.CanRead(route.Device)) return normal;
        if (route.Samples.UnverifiedPreview != null) route.Failures = 0;
        return route.Failures <= 1 ? TimeSpan.FromSeconds(90) : normal;
    }

    // Discard rather than hide the estimate. Disconnecting another headset
    // does not retrospectively establish which one sent the earlier packet.
    private void DiscardAmbiguousPreview(Route route)
    {
        if (route.Samples.UnverifiedPreview is not { } signal) return;
        if (!route.Present || !signal.MayPreview(route.Device) || routes.Values.Any(peer =>
            peer.Present && signal.HasOtherTarget(route.Device, peer.Device)))
            route.Samples.DiscardPreview();
    }
}
