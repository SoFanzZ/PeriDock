using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // Only a fresh reading on a recognised, authorised transport can supply an
    // identity. A catalogue match or a saved receiver address cannot create one.
    private bool pendingIdentityReview;

    private void ForgetUnitEvidence()
    {
        pendingIdentityReview = false;
        hasInventory = false;
        foreach (var route in routes.Values)
        {
            route.PhysicalIdentity = null;
            route.VerifiedKind = null;
            route.Transition = default;
        }
    }

    private static bool ValidUnit(string? value) => value is { Length: 32 } &&
        value.All(char.IsAsciiHexDigitUpper) && value.Any(c => c != '0') && value.Any(c => c != 'F');

    private static bool IdentitySource(Endpoint d) => d is
        { Vendor: Vendor.Other, BatteryProtocol: "HidPlus", PreviewProtocol: true, UsbMatch: UsbMatch.Preview,
          FixedReceiverRoles: false, ConfirmedIdentity: null, DiscoveryError: Failure.None, Interfaces.Count: > 0 }
        && d.Interfaces.All(h => h.Vid == 0x046D);

    private void ObserveIdentity(Route route, Observation report)
    {
        var d = route.Device;
        if (!IdentitySource(d)) return;
        if (report is not { State: LinkState.Online, Error: Failure.None,
            Cells: [{ Source: Origin.VendorHid, SampledAt: not null }, ..] })
        {
            if (d.Link == LinkKind.Cable) CheckAutomaticPair(d, null);
            route.PhysicalIdentity = null;
            route.VerifiedKind = null;
            return;
        }
        if (d.Link == LinkKind.Cable && d.Key is { Slot: null, Child: null } && report.BindingToken == null)
        {
            if (route.Session.CheckedPhysicalIdentity)
            {
                if (route.PhysicalIdentity != null && !preferences.Groups.ContainsKey(d.Id)) pendingIdentityReview = true;
                return;
            }
            route.Session.CheckedPhysicalIdentity = true;
        }
        else if (d.Link != LinkKind.Receiver || d.Key.Slot is not (>= 1 and <= 6) ||
            d.Key.Slot > d.ReceiverSlots || !ValidUnit(report.BindingToken) ||
            d.Key.Child != report.BindingToken ||
            preferences.Bindings.GetValueOrDefault(route.DiscoveryId) != d.Key.Child) return;

        var unit = ValidUnit(report.PhysicalIdentity) ? report.PhysicalIdentity : null;
        var kind = route.Session.ReportedKind ?? d.Kind;
        if (kind is not (DeviceKind.Mouse or DeviceKind.Keyboard)) unit = null;
        CheckAutomaticPair(d, unit);
        if (unit != null && (unit != route.PhysicalIdentity || !preferences.Groups.ContainsKey(d.Id)))
            pendingIdentityReview = true;
        route.PhysicalIdentity = unit;
        route.VerifiedKind = unit != null ? kind : null;
    }

    // A pair-scoped verifier lets a returning cable disprove its old membership
    // without putting a reusable unit ID in settings, logs or a portable export.
    private static string PairProof(string radio, string unit) =>
        DeviceAssociations.SuggestionKey("HidPlus/receiver/" + radio, "HidPlus/unit/" + unit);

    private bool CheckAutomaticPair(Endpoint device, string? unit)
    {
        if (!preferences.Groups.TryGetValue(device.Id, out var owner)) return false;
        string? cable = device.Link == LinkKind.Cable ? device.Id :
            preferences.Groups.FirstOrDefault(p => p.Value == owner && p.Key != owner).Key;
        if (cable == null || preferences.KnownConnections.GetValueOrDefault(cable)?.PairProof is not { } proof ||
            unit != null && PairProof(owner, unit) == proof) return false;
        return ReleaseAutomaticPair(owner, cable);
    }

    private bool ReleaseAutomaticPair(string owner, string cable)
    {
        if (preferences.Groups.GetValueOrDefault(owner) != owner || preferences.Groups.GetValueOrDefault(cable) != owner ||
            preferences.Groups.Count(p => p.Value == owner) != 2 ||
            preferences.KnownConnections.GetValueOrDefault(cable) is not { PairProof: not null } prior) return false;
        // Reclassification can run before either route has been reconstructed.
        // Reconcile alert origins from the stored membership, not a UI snapshot.
        var before = preferences.BoundAlerts.Count == 0 ? null : preferences.Copy();
        preferences.KnownConnections[cable] = prior with { PairProof = null };
        preferences.Groups.Remove(cable);
        preferences.Groups.Remove(owner);
        if (before != null) BindingAlerts.RestoreMembership(preferences, before);
        return true;
    }

    // Wait for the other scheduled HID++ reads. A duplicate identifier must
    // never win by completing I/O ahead of the second mouse or keyboard.
    private bool ReviewIdentities()
    {
        if (!inventoryReady || disposed || suspended || removedWhileScanning != null || UsbError != Failure.None ||
            routes.Values.Any(r => r.Session.Running && r.Device.BatteryProtocol == "HidPlus")) return false;
        pendingIdentityReview = false;
        bool changed = false;
        foreach (var group in routes.Values.Where(r => r.PhysicalIdentity != null)
            .GroupBy(r => r.PhysicalIdentity!, StringComparer.Ordinal))
        {
            if (group.Count() > 2)
            {
                foreach (var r in group.Where(r => r.Device.Link == LinkKind.Cable))
                    if (preferences.Groups.TryGetValue(r.Device.Id, out var owner) &&
                        preferences.KnownConnections.GetValueOrDefault(r.Device.Id)?.PairProof != null)
                        changed |= ReleaseAutomaticPair(owner, r.Device.Id);
                continue;
            }
            if (group.Count() != 2) continue;
            var cable = group.First();
            var radio = group.Last();
            if (radio.Device.Link == LinkKind.Cable) (radio, cable) = (cable, radio);
            if (radio.Device.Link != LinkKind.Receiver || cable.Device.Link != LinkKind.Cable ||
                radio.Device.BusId == cable.Device.BusId || radio.VerifiedKind != cable.VerifiedKind ||
                (!radio.Present && !cable.Present) || Paused(radio) || Paused(cable) ||
                preferences.Bindings.GetValueOrDefault(radio.DiscoveryId) != radio.Device.Key.Child) continue;
            changed |= JoinVerifiedPair(radio.Device.Id, cable.Device.Id, group.Key);
        }
        if (changed) Save();
        return changed;
    }

    private bool JoinVerifiedPair(string radio, string cable, string unit)
    {
        // The receiver child, unlike the USB port, has a verified owner.
        // Never discard a separate cable profile, existing link or undo action.
        if (preferences.Groups.Count + 2 > Preferences.DeviceLimit ||
            preferences.Groups.ContainsKey(radio) || preferences.Groups.ContainsKey(cable) ||
            preferences.Groups.ContainsValue(radio) || preferences.Groups.ContainsValue(cable) ||
            preferences.Devices.ContainsKey(cable) || preferences.PanelPositions.ContainsKey(cable) ||
            preferences.Pinned == cable || Suppressed(radio, cable) ||
            preferences.KnownConnections.GetValueOrDefault(cable) is not { } info ||
            lastBinding != null && !lastBinding.Expires.Due) return false;
        var cards = Snapshot();
        if (cards.FirstOrDefault(c => c.Id == radio) is not { CanSplit: false } first ||
            cards.FirstOrDefault(c => c.Id == cable) is not { CanSplit: false } second ||
            DeviceAssociations.Suggest(first, cards, out var reason)?.Id != cable ||
            reason != AssociationReason.PhysicalIdentity || DeviceAssociations.GetConflict(first, second) != null)
            return false;
        DeviceLayout.Merge(preferences, first, second);
        preferences.KnownConnections[cable] = info with { PairProof = PairProof(radio, unit) };
        var alerts = BindingAlerts.ForGroup(preferences, cable);
        BindingAlerts.Join(preferences, first, secondary: false);
        BindingAlerts.Join(preferences, second, secondary: true);
        BindingAlerts.Combine(preferences, radio, alerts);
        // No new session or poll. Active readings and history keep their own channel keys.
        return true;
    }
}
