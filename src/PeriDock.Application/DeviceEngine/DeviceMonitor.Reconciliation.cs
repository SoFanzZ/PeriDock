using PeriDock.Application.DeviceEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private bool hasInventory;

    private void Reconcile(ScanResult scan)
    {
        if (scan.UsbError != Failure.None) ForgetUnitEvidence();
        var seen = new HashSet<string>();
        bool remembered = false;
        // Compare old evidence before updating any peers. Otherwise the result would
        // depend on whether discovery enumerated the cable or Bluetooth first.
        if (routes.Count != 0)
        {
            // A lost removal event must retire the previous radio property, not
            // the new value that arrived in this same scan.
            foreach (var priorCable in routes.Values)
                if (priorCable.Present && priorCable.Device.IsWired && scan.ErrorFor(priorCable.Device.Link) == Failure.None &&
                    !scan.Endpoints.Any(d => d.Key == priorCable.Device.Key))
                    MarkAbsent(priorCable, Failure.None);
            foreach (var device in scan.Endpoints)
                if (device.IsWired && scan.ErrorFor(device.Link) == Failure.None &&
                    (!device.IsSystemGamepad || preferences.GamepadsEnabled) &&
                    (!routes.TryGetValue(device.Id, out var prior) || !prior.Present) &&
                    removedWhileScanning?.Any(item => item.Affects(device)) != true)
                    RecheckBoundWireless(DeviceLayout.GroupOf(device, preferences), unplugged: false);
        }
        foreach (var original in WithSelectedSlots(scan.Endpoints))
        {
            if (original.IsSystemGamepad && !preferences.GamepadsEnabled) continue;
            if (removedWhileScanning is { Count: > 0 } lost && lost.Any(item => item.Affects(original))) continue;
            if (!seen.Add(original.Id)) continue;
            routes.TryGetValue(original.Id, out var route);
            var device = original is { PhysicalIdentity: null, RecentTransition: false, SkipPhysicalIdentityProbe: false,
                CablePlan: CableReadPlan.CatalogOnly, ReadSessionHint: null, RespondingToInput: false,
                AutomaticRead: false } ? original : original with
                {
                    PhysicalIdentity = null, RecentTransition = false, SkipPhysicalIdentityProbe = false,
                    CablePlan = CableReadPlan.CatalogOnly, ReadSessionHint = null, RespondingToInput = false,
                    AutomaticRead = false
                };
            if (!original.FixedReceiverRoles && original.Key is { Slot: not null, Child: null })
            {
                var token = preferences.Bindings.GetValueOrDefault(original.Id) ?? route?.Device.Key.Child;
                if (token != null) device = device with { Key = device.Key with { Child = token } };
            }
            bool replaced = route == null;
            // A replacement on the same USB port might expose a Windows battery
            // property instead of HID++. Do not lend it the receiver's profile.
            if (device.Link == LinkKind.Cable && !IdentitySource(device))
                remembered |= CheckAutomaticPair(device, null);
            if (route == null)
            {
                remembered |= UpgradeUsbBinding(device, scan);
                var telemetry = new Telemetry(device.FixedReceiverRoles ? null : preferences.Last.GetValueOrDefault(device.Id), time);
                route = new Route(device, telemetry) { DiscoveryId = original.Id };
                if (hasInventory && scan.ErrorFor(device.Link) == Failure.None &&
                    (!device.IsBluetooth || device.Connection == LinkState.Online)) MarkTransition(route);
                routes.Add(original.Id, route);
            }
            else
            {
                var change = EndpointTransition.Compare(route.Device, device, route.Present,
                    route.Session.Running, route.Samples.Last.Count != 0);
                if (hasInventory && scan.ErrorFor(device.Link) == Failure.None &&
                    (!route.Present || device.IsBluetooth && route.Device.Connection != device.Connection &&
                        device.Connection is LinkState.Online or LinkState.Offline)) MarkTransition(route);
                if (route.PhysicalIdentity != null && (!route.Present || !device.SameHardware(route.Device)))
                {
                    route.PhysicalIdentity = null;
                    route.VerifiedKind = null;
                }
                if (change.ReviewUsbBinding) remembered |= UpgradeUsbBinding(device, scan);
                replaced = change.RevokeTrial;
                if (change.RevokeTrial) route.StopTrial(PreviewStop.Connection);
                if (change.EndSession)
                    Invalidate(route, device.Connection, Failure.Unavailable, change.RememberPrevious);
                if (change.ResetPoll) route.Poll = default;
                if (change.BluetoothReturning) route.Session.BluetoothReturning = true;
                route.Device = device;
                route.Present = true;
            }

            route.LastSeen = time.GetTimestamp();
            if (device.PreviewProtocol || route.ReadingFingerprint != null)
                remembered |= ReconcileReading(route, replaced);
            // Catalogue matches can be remembered even if the first read was busy or the
            // mouse was asleep. Do not collect an inventory of unrelated USB peripherals.
            if (device.ReceiverSlots == 0 && device.Label != null &&
                device.Link is LinkKind.Cable or LinkKind.Receiver or LinkKind.NearLink)
                remembered |= RememberConnection(device);
            if (device.IsBluetooth && device.Connection != LinkState.Online)
            {
                RememberOffline(route);
                route.Samples.Invalidate(device.Connection,
                    device.Connection == LinkState.Offline ? Failure.Disconnected : Failure.Unavailable);
            }
        }
        if (scan.UsbError == Failure.None && scan.BluetoothError == Failure.None) hasInventory = true;
        if (remembered) Save();
        foreach (var pair in routes)
        {
            if (seen.Contains(pair.Key) || !pair.Value.Present) continue;
            var error = scan.ErrorFor(pair.Value.Device.Link);
            MarkAbsent(pair.Value, error);
        }

        // Keep recent offline cards for comparison and manual merging. Hot-plugging transient USB devices must
        // not leave an unbounded set of inactive sessions in a long-lived tray process.
        if (routes.Count > 64)
        {
            var expired = routes.Values.Where(r => !r.Present && !preferences.Devices.ContainsKey(Group(r))
                    && !preferences.Groups.ContainsKey(r.Device.Id) && preferences.Pinned != Group(r))
                .OrderByDescending(r => r.LastSeen).Skip(64).ToArray();
            foreach (var route in expired)
            {
                routes.Remove(route.DiscoveryId);
                Track(EndSessionAsync(route.Session, route.Device.BusId));
            }
        }
    }
}
