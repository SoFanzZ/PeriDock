using PeriDock.Core;

namespace PeriDock.Application;

public enum ActivityIssue { None, ListenerUnavailable, SourceUnclear }

// Valid only for this live session. No native path, input content or durable identity.
public readonly record struct ReceiverWakeTarget(DeviceKind Kind, string InterfaceKey, long Session,
    string? AlternateInterfaceKey = null)
{
    // A short observation can veto an idle check. It never authorizes a wake.
    public bool ObserveOnly { get; init; }

    public bool Matches(DeviceKind kind, string source) => kind == Kind && !string.IsNullOrEmpty(source) &&
        (InterfaceKey == source || AlternateInterfaceKey == source);
}

public sealed partial class DeviceMonitor
{
    private bool mouseUnavailable, keyboardUnavailable;

    // The desktop reports registration failures by input class. No native
    // handle or user input is retained. Keep returning targets for recovery.
    public void SetReceiverListenerFailures(bool mouse, bool keyboard)
    {
        lock (sync)
        {
            if (disposed || mouse == mouseUnavailable && keyboard == keyboardUnavailable) return;
            mouseUnavailable = mouse;
            keyboardUnavailable = keyboard;
        }
        PublishChange(SnapshotReason.Presentation);
    }

    private bool ListenerUnavailable(DeviceKind kind) =>
        kind == DeviceKind.Mouse ? mouseUnavailable : keyboardUnavailable;

    private ActivityIssue ActivityProblem(Route route)
    {
        if (route.Session.WakeTarget != null || suspended || !inventoryReady ||
            !route.ActivityOnly && !mouseUnavailable && !keyboardUnavailable)
            return ActivityIssue.None;
        var target = ActivityTarget(route, out bool unclear);
        if (unclear && route.ActivityOnly) return ActivityIssue.SourceUnclear;
        return target is { } t && ListenerUnavailable(t.Kind) ? ActivityIssue.ListenerUnavailable : ActivityIssue.None;
    }

    public IReadOnlyList<ReceiverWakeTarget> ReceiverActivityTargets()
    {
        lock (sync)
        {
            // Retain the current session's hint during an unrelated rescan. CheckReceiverLinksAsync
            // cannot issue I/O until the new inventory is ready and the same session still matches.
            if (disposed || suspended || !inventoryReady && removedWhileScanning == null) return [];
            List<ReceiverWakeTarget>? targets = null;
            foreach (var route in routes.Values)
            {
                if (route.Session.WakeTarget != null) continue;
                if (route.Session.Watch is { Observation: { } observation, Next.Due: false } &&
                    Watchable(route) && ObservationTarget(route) == observation)
                    (targets ??= []).Add(observation);
                else if (ActivityTarget(route) is { } target)
                    (targets ??= []).Add(target);
            }
            return targets is null ? [] : targets;
        }
    }

    // Wake hints can only advance an already-authorized read. Neither a VID/PID
    // nor an alias, binding, or general desktop activity identifies the source.
    private ReceiverWakeTarget? ActivityTarget(Route route) => ActivityTarget(route, out _);

    private ReceiverWakeTarget? ActivityTarget(Route route, out bool unclear)
    {
        unclear = false;
        var session = route.Session;
        var device = route.Device;
        if (route.ActivityOnly)
        {
            // The normal poll deadline is a minimum interval between two real
            // inputs, never a timer that talks to the receiver on its own.
            if (session.Running || !route.Poll.Due || !route.ReadCooldown.Due ||
                !device.AutoReadCandidate || device.Link != LinkKind.Receiver && !(device.FamilyMatch && device.Link == LinkKind.NearLink) ||
                device.Kind is not (DeviceKind.Mouse or DeviceKind.Keyboard) && !SingleMouseSlot(device)) return null;
        }
        else if (session.ActivityUsed ||
            !route.ReadCooldown.Due && !(route.SessionDelay && route.Samples.Error == Failure.Timeout) ||
            route.Samples.Error is not (Failure.Disconnected or Failure.Timeout or Failure.Pending) ||
            route.Samples.HasPendingZero || route.Samples.NeedsWakeConfirmation || route.Samples.HasLiveEvidence)
            return null;
        if (session.ReadingDetails || session.Adapter == null || session.Subscription != null ||
            session.Watch?.RetryBattery == true || !route.Present || route.PushOnly ||
            device.ReceiverSlots != 0 && (!route.ActivityOnly || !SingleMouseSlot(device)) ||
            device.Kind is not (DeviceKind.Mouse or DeviceKind.Keyboard) && !SingleMouseSlot(device) ||
            device is not { Link: LinkKind.Receiver or LinkKind.NearLink,
                UsbMatch: UsbMatch.VerifiedPath or UsbMatch.Preview, BatteryProtocol.Length: > 0,
                Interfaces: { Count: > 0 } ports, ListenOnly: false, PollSensitive: false,
                FixedReceiverRoles: false, DiscoveryError: Failure.None } ||
            device.ConflictingUsbIdentity || device.PreviewProtocol && !route.PreviewEnabled ||
            !ReadingReady(route) || Paused(route) || OtherModeActive(route)) return null;
        if (!route.ActivityOnly && route.Samples.Error == Failure.Pending &&
            route.Samples.View(device, false, time.GetUtcNow()).State != LinkState.NoResponse) return null;
        // At this point the read is due. Only ambiguity or missing source
        // information can still prevent this route being armed.
        var target = UniqueInput(route, ports);
        unclear = target == null;
        return target;
    }

    private ReceiverWakeTarget? ObservationTarget(Route route)
    {
        if (route.Device is not { UsbMatch: UsbMatch.VerifiedPath, Interfaces: { Count: > 0 } ports,
                ConflictingUsbIdentity: false, DiscoveryError: Failure.None } || !ReadingReady(route))
            return null;
        return UniqueInput(route, ports, observing: true) is { } target ? target with { ObserveOnly = true } : null;
    }

    private ReceiverWakeTarget? UniqueInput(Route route, IReadOnlyList<HidInterface> ports, bool observing = false)
    {
        var device = route.Device;
        var session = route.Session;
        string? key = null, alternate = null;
        var kind = SingleMouseSlot(device) ? DeviceKind.Mouse : device.Kind;
        int usage = kind == DeviceKind.Mouse ? 2 : 6;
        foreach (var port in ports)
        {
            if (port.Page != 1 || port.Usage != usage || port.InputLength <= 0) continue;
            // A reviewed Razer MI01 auxiliary pointer can represent macro
            // activity. Only MI00 may authorize a wireless status request.
            if (route.ActivityOnly && device.BatteryProtocol == "RazerFeature" &&
                port is { Vid: 0x1532, Interface: 1, PointerReport: 10, InputLength: 9,
                    OutputLength: 0, FeatureLength: 0 }) continue;
            if (string.IsNullOrEmpty(port.HandleKey)) return null;
            var source = port.InputSourceAlias ?? port.HandleKey;
            if (key == null) key = source;
            // Only explicitly identified single-mouse layouts may share
            // one session and a single wake read across two collections.
            else if (alternate == null && key != source &&
                (device.UsbMatch == UsbMatch.VerifiedPath && (observing || session.Watch is { Link.Online: false }) ||
                 device is { DualPointer: true, AutoReadCandidate: true, Kind: DeviceKind.Mouse,
                     Link: LinkKind.Receiver, UsbMatch: UsbMatch.Preview })) alternate = source;
            else return null;
        }
        if (key == null) return null;
        var target = new ReceiverWakeTarget(kind, key, session.PreviewId, alternate);
        foreach (var peer in routes.Values)
        {
            if (peer == route || !peer.Present) continue;
            if (peer.Device.BusId == device.BusId ||
                peer.Device.Interfaces?.Any(p => target.Matches(kind, p.InputSourceAlias ?? p.HandleKey)) == true)
                return null;
        }
        return target;
    }

    public bool RequestReceiverWake(ReceiverWakeTarget target, uint queuedMilliseconds = 0)
    {
        lock (sync)
        {
            if (target.ObserveOnly || disposed || suspended || !inventoryReady && removedWhileScanning == null ||
                queuedMilliseconds >= 3000 - 450 || ListenerUnavailable(target.Kind)) return false;
            foreach (var route in routes.Values)
            {
                var active = route.Session;
                if (active.PreviewId != target.Session || active.WakeTarget != null || active.Running ||
                    ActivityTarget(route) != target) continue;
                // Let the radio settle. A burst of input cannot postpone this deadline.
                active.WakeTarget = target;
                active.WakeDelay = new(time, TimeSpan.FromMilliseconds(450));
                active.WakeExpiry = new(time, TimeSpan.FromMilliseconds(3000 - queuedMilliseconds));
                return true;
            }
            return false;
        }
    }
}
