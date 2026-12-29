using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class Telemetry
{
    // Preview only. A nearby radio never joins live or accepted, and can
    // neither confirm a charging transition nor provide a last-known level.
    private EarbudSignal? nearby;
    private EvidenceAge nearbyAge;
    private int? nearbyWindowsLevel;
    internal EarbudSignal? UnverifiedPreview => nearby;
    internal void DiscardPreview() => nearby = null;

    internal bool WindowsLevelExpiredOrReplaced(int percent, DateTimeOffset now)
    {
        var aggregate = accepted.GetValueOrDefault(Cell.Main);
        // A verified packet can replace the main cell itself or split it
        // into buds. Do not revive that old Windows value after a restart.
        foreach (var item in accepted.Values)
            if (item.Value.Source == Origin.BluetoothAdvert && item.SupersededWindowsPercent == percent &&
                (aggregate?.EvidenceAt == null || item.EvidenceAt >= aggregate.EvidenceAt)) return true;
        if (aggregate is not { Value.Source: Origin.Windows, EvidenceAt: { } seen } ||
            aggregate.Value.Percent != percent) return false;
        var age = ReadingPolicy.MaxAge(DeviceKind.Headset, Origin.Windows);
        // A saved property has no local elapsed timer until the first read.
        // Preserve observed expiration even if a later clock change rolls back.
        var timestamp = clock.GetTimestamp();
        if (seen <= now) ages.TryAdd(Cell.Main, new(timestamp, now - seen));
        return !StillFresh(aggregate, now, timestamp, age);
    }

    private void RememberNearby(EarbudSignal preview, DateTimeOffset now, int? systemPercent)
    {
        if (preview.Cells is not { Count: > 0 and <= 3 } ||
            preview.Cells[0].SampledAt is not { } at || now < at || now - at > TimeSpan.FromSeconds(4) ||
            preview.Cells.Any(c => c is not { IsValid: true, Source: Origin.BluetoothAdvert, Percent: not null } ||
                c.ReadAt > now || c.SampledAt != at) ||
            preview.Cells.Select(c => c.Position).Distinct().Count() != preview.Cells.Count) return;
        nearbyAge = new(clock.GetTimestamp(), now - at);
        nearbyWindowsLevel = systemPercent;
        nearby = preview;
    }

    private EarbudSignal? NearbyPreview(Endpoint device, bool paused, DateTimeOffset now)
    {
        if (nearby == null) return null;
        if (!paused && error == Failure.Unavailable && state == LinkState.Online &&
            device.SystemPercent == nearbyWindowsLevel && nearby.MayPreview(device) &&
            nearby.Cells[0].SampledAt is { } at && at <= now &&
            !nearbyAge.Check(clock, clock.GetTimestamp(), now - at, TimeSpan.FromMinutes(2)).Expired)
            return nearby;
        return nearby = null;
    }
}

public sealed partial class DeviceMonitor
{
    private bool NeedsPassiveEarbudFallback(Route route) =>
        route.Device is { Link: LinkKind.Bluetooth, SystemPercent: int level } &&
        route.Session.Capabilities.HasFlag(Capability.PassiveEarbudScan) && IEarbudBatterySource.CanReceive(route.Device) &&
        (MatchesOfflineCache(route) || route.Samples.WindowsLevelExpiredOrReplaced(level, time.GetUtcNow()));

    private bool RequestVisibleEarbudCheck(DeviceCard card)
    {
        if (!card.Online || card.Options.Hidden || card.Device.PreviewProtocol ||
            !card.Active.Capabilities.HasFlag(Capability.PassiveEarbudScan) || !IEarbudBatterySource.CanReceive(card.Device) ||
            card.Active is not { BusReleased: false, Current.Count: 0, NearbyEarbuds: null } ||
            !(card.Active.Stale || card.Active.Error is Failure.Unavailable or Failure.Cached)) return false;
        var route = routes.Values.FirstOrDefault(r => r.Device.Id == card.Device.Id);
        if (route == null || !route.Present || route.Session.Running || !route.Poll.Scheduled ||
            !route.ReadCooldown.Due || !route.LinkCooldown.Due || !route.Session.EarbudPanelCooldown.Due ||
            OtherModeActive(route) || !(IEarbudBatterySource.CanRead(route.Device) || NeedsPassiveEarbudFallback(route)))
            return false;
        // At most one expedited opening per five minutes, and always at
        // least a minute since the last read. Use the normal read queue.
        route.Session.EarbudPanelCooldown = new(time, TimeSpan.FromMinutes(5));
        route.Poll = default;
        return true;
    }

    private static TimeSpan PassiveEarbudInterval(Route route, Failure error, TimeSpan normal)
    {
        // Classic Bluetooth here only listens. Allow a second window on the
        // first miss, then back off normally. Never retry battery service
        // queries or bypass denied scan permissions to refresh an estimate.
        if (error != Failure.Unavailable || route.Device.Link != LinkKind.Bluetooth ||
            !route.Session.Capabilities.HasFlag(Capability.PassiveEarbudScan)) return normal;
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
