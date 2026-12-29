using PeriDock.Application.DeviceEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private static bool NeedsRead(Route route) => (!route.ActivityOnly || route.Session.Adapter == null) &&
        route.ReadCooldown.Due && (route.Poll.Due ||
        route.Session.BluetoothWakeRequested || route.Samples.NeedsPostChargeRead ||
        (route.Session.Subscription != null && route.Session.SnapshotDeadline.Scheduled &&
            (route.Samples.MultipleParts || route.Session.Subscription is IBatteryLevelSubscription { MultipleBatteries: true }) &&
            route.Session.SnapshotDeadline.Due));

    private readonly record struct MatchWork(Route Route, Session Session, Endpoint Device,
        long UpdateNumber, bool Requested, Endpoint ReadEndpoint, AdapterSelection Selection = default);

    private readonly record struct ReadPlan(List<MatchWork>? Candidates, HashSet<string>? Cooling,
        HashSet<string>? Running, Dictionary<string, PollDelay>? Protection);

    private static PollDelay ManualReadDelay(Route route)
    {
        var delay = route.ReadCooldown;
        if (route.Session.SlotRetry.Remaining > delay.Remaining) delay = route.Session.SlotRetry;
        if (route.Samples.NeedsWakeConfirmation && route.Poll.Remaining > delay.Remaining) delay = route.Poll;
        return delay;
    }

    // Called under sync. Keep route references only for validation when committing.
    private ReadPlan PlanReads(bool force, string? only, string? channel)
    {
        List<MatchWork>? candidates = null;
        HashSet<string>? cooling = null, running = null;
        Dictionary<string, PollDelay>? protection = null;
        foreach (var route in routes.Values)
        {
            if (!route.Present || Paused(route) || route.Session.Subscription is IStatusSubscription)
                continue;
            bool requested = force && (only == null || Group(route) == only) &&
                (channel == null || route.Device.Id == channel);
            if (route.Session.Running)
            {
                if (requested) (running ??= []).Add(route.Device.Id);
                continue;
            }
            if (route.Device.IsBluetooth && route.Device.Connection != LinkState.Online) continue;
            if (route.Device.PreviewProtocol && !route.PreviewEnabled)
            {
                if (requested || route.Poll.Due)
                {
                    route.Samples.Invalidate(LinkState.Unknown, Failure.PreviewDisabled);
                    route.Poll = PollDelay.Disabled;
                }
                continue;
            }
            // An early manual retry cannot confirm this level. Counting it as
            // another unstable sample would postpone the scheduled follow-up.
            if (requested && ManualReadDelay(route) is { Due: false } delay)
            {
                (cooling ??= []).Add(route.Device.Id);
                (protection ??= [])[route.Device.Id] = delay;
                continue;
            }
            // A bound cable can arrive in the same scan as the hint.
            // Keep the original poll deadline if the hint no longer applies.
            if (route.Session.BluetoothWakeRequested && (route.Poll.Due || OtherModeActive(route)))
                route.Session.BluetoothWakeRequested = false;
            if (route.ActivityOnly && route.Session.Adapter != null)
            {
                if (requested && route.Samples.Error == Failure.AccessDenied && route.ReadCooldown.Due)
                {
                    // The user released the driver and asked to retry. Re-arm
                    // the watcher, but still require a new source-specific hint.
                    route.Poll = default;
                    route.Samples.Invalidate(LinkState.Unknown, Failure.Pending);
                }
                continue;
            }
            if (!requested && !NeedsRead(route)) continue;
            (candidates ??= []).Add(new(route, route.Session, route.Device, route.UpdateNumber, requested, route.ReadEndpoint));
        }
        return new(candidates, cooling, running, protection);
    }

    // Outside sync. Inspect only the captured device descriptor, never live route state.
    private void ResolveMatches(List<MatchWork> candidates, CancellationToken token)
    {
        for (int i = 0; i < candidates.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var work = candidates[i];
            candidates[i] = work with { Selection = AdapterSelection.Resolve(adapters, work.ReadEndpoint) };
        }
    }

    private bool CanCommit(MatchWork work, string? only, out bool requested)
    {
        requested = false;
        var route = work.Route;
        // A path can be removed and reused while a candidate is being evaluated.
        // Revalidate the exact session, read generation, intent and access at commit.
        if (!route.Present || !ReferenceEquals(route.Session, work.Session) ||
            !ReferenceEquals(route.Device, work.Device) || route.UpdateNumber != work.UpdateNumber ||
            work.ReadEndpoint.ListenOnly != route.ReadEndpoint.ListenOnly ||
            work.ReadEndpoint.AutomaticRead != route.ReadEndpoint.AutomaticRead ||
            route.Session.Running || route.Session.Subscription is IStatusSubscription || Paused(route) ||
            (route.Device.PreviewProtocol && !route.PreviewEnabled) ||
            !routes.TryGetValue(route.DiscoveryId, out var current) || !ReferenceEquals(current, route))
            return false;
        requested = work.Requested && (only == null || Group(route) == only);
        return requested ? ManualReadDelay(route).Due : NeedsRead(route);
    }

    // Called under sync. Schedule I/O on the existing serialized bus lanes.
    private void CommitMatches(List<MatchWork> candidates, string? only, List<Task> jobs)
    {
        Dictionary<string, Task>? slotBatches = null;
        foreach (var work in candidates)
        {
            var route = work.Route;
            if (!CanCommit(work, only, out bool requested)) continue;

            var match = work.Selection;
            var adapter = match.Adapter;
            route.Session.Adapter = adapter;
            route.Session.AdapterConflict = match.Outcome == MatchOutcome.Conflicting;
            route.Session.ReadStage = adapter == null ? ReadStage.Selection : ReadStage.Unknown;
            route.Session.Capabilities = match.Capabilities;
            if (match.Outcome == MatchOutcome.Failed)
            {
                var error = match.Error;
                route.Samples.Invalidate(LinkState.Unknown, error);
                SetDue(route, error);
                CheckReadingFailure(route, error);
                Fault?.Invoke(error);
                continue;
            }
            if (adapter is null)
            {
                // A directly attached keyboard can be online without any battery service.
                // Never infer a live wireless child from the presence of its receiver.
                var state = route.Device.ConfirmsPresence
                    ? LinkState.Online : LinkState.Unknown;
                route.Samples.Invalidate(state, Failure.Unsupported);
                route.Poll = PollDelay.Disabled;
                CheckReadingFailure(route, Failure.Unsupported);
                continue;
            }
            if (route.ActivityOnly)
            {
                // Discovery arms the input watcher, even on an explicit full refresh.
                // A connected USB receiver alone cannot authorize its first radio request.
                route.Samples.Invalidate(LinkState.Unknown, Failure.Pending);
                route.Poll = default;
                continue;
            }
            if (route.Session.Subscription == null && route.Session.Registration is { RetryOnRequest: true } registration &&
                (requested || (registration.RetryAfter.Scheduled && registration.RetryAfter.Due)))
                route.Session.Registration = null;
            // A Windows aggregate can hide independent BAS readings. Check once per
            // headset session, then follow the normal schedule for the winning source.
            bool probe = !route.Session.CheckedHeadsetService && route.Device is
                { Kind: DeviceKind.Headset, Link: LinkKind.BluetoothLE };
            route.Session.CheckedHeadsetService |= probe;
            bool fresh = requested || probe || route.Session.BluetoothWakeRequested ||
                route.Samples.HasAbsentParts || MatchesOfflineCache(route) ||
                route.Samples.NeedsDirectRead(route.Device, time.GetUtcNow());
            // Give each explicitly selected slot its own bounded query interval.
            // A batch of sleeping siblings must not spend a later slot's timeout
            // before it has even reached the receiver. Other buses stay concurrent.
            bool slotted = IsSlotted(route.Device);
            var prior = slotted ? slotBatches?.GetValueOrDefault(route.Device.BusId) : null;
            var job = StartRead(route, adapter, fresh, prior);
            if (slotted) (slotBatches ??= [])[route.Device.BusId] = job;
            jobs.Add(job);
        }
    }
}
