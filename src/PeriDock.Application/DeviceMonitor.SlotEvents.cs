using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // A single passive reader per receiver, not one per paired peripheral.
    // No event can create a route or opt another slot into a preview.
    private sealed class SlotFeed
    {
        public IAsyncDisposable? Lease;
        public int Users;
    }

    private bool SlotReady(Route route, Session active) => IsActive(route, active) && route.PreviewEnabled &&
        IsSlotted(route.Device) && route.Device is { PollSensitive: false, FixedReceiverRoles: false,
            ConflictingUsbIdentity: false, UsbMatch: UsbMatch.Preview } && ReadingReady(route);

    private async Task AttachSlotFeedAsync(Route route, Session active, IReceiverSlotEvents source,
        CancellationToken token)
    {
        var endpoint = route.Device;
        try
        {
            await runner.RunAsync(endpoint.BusId, async ct =>
            {
                lock (sync)
                {
                    if (active.TriedSlotFeed || !SlotReady(route, active)) return false;
                    active.TriedSlotFeed = true;
                    foreach (var peer in routes.Values)
                    {
                        if (peer.Device.BusId != endpoint.BusId || peer.Session.SlotFeed is not { } shared) continue;
                        if (peer.Session.Adapter != active.Adapter ||
                            !(endpoint with { Key = peer.Device.Key }).SameHardware(peer.Device, releasingSlot: true))
                            return false;
                        active.SlotFeed = shared;
                        shared.Users++;
                        return true;
                    }
                }
                var feed = new SlotFeed();
                var lease = source.ListenForSlotLinks(endpoint, hint => OnSlotLink(feed, hint), ct);
                if (lease == null) return false;
                lock (sync)
                {
                    if (!ct.IsCancellationRequested && SlotReady(route, active))
                    {
                        feed.Lease = lease;
                        feed.Users = 1;
                        active.SlotFeed = feed;
                        return true;
                    }
                }
                await ReleaseAsync(lease).ConfigureAwait(false);
                return false;
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // An optional event handle may be unavailable or busy. Preserve
            // the real battery result and the independent polling deadline.
            Fault?.Invoke(DeviceErrors.From(ex));
        }
    }

    // Called under sync, in the same order as receiver session teardown.
    private Task DetachSlotFeed(Session active, string bus)
    {
        var feed = active.SlotFeed;
        active.SlotFeed = null;
        active.SlotWakePending = false;
        active.SlotOffline = false;
        return feed != null && --feed.Users == 0 && feed.Lease != null
            ? CloseSubscriptionAsync(bus, feed.Lease) : Task.CompletedTask;
    }

    private bool CanWakeSlot(Route route, Session active) => active.SlotFeed != null &&
        !active.ActivityUsed && !active.ReadingDetails && SlotReady(route, active) &&
        route.Samples.Error is Failure.Disconnected or Failure.Timeout or Failure.Pending &&
        !route.Samples.HasPendingZero && !route.Samples.NeedsWakeConfirmation &&
        !route.Samples.HasLiveEvidence && !OtherModeActive(route);

    private void OnSlotLink(SlotFeed feed, ReceiverSlotLink hint)
    {
        lock (sync)
        {
            var route = routes.Values.FirstOrDefault(r => r.Session.SlotFeed == feed && r.Device.Key.Slot == hint.Slot);
            if (route == null || !SlotReady(route, route.Session)) return;
            var active = route.Session;
            if (!hint.Online)
            {
                active.SlotWakePending = false;
                if (route.Samples.Error == Failure.Disconnected)
                {
                    // A late poll started while already offline must not
                    // reinstate a sample predating this loss of radio link.
                    if (active.Running) route.UpdateNumber++;
                    if (active.SlotOffline) return;
                }
                else
                {
                    if (route.Samples.Error is not (Failure.None or Failure.Timeout or Failure.Pending)) return;
                    Accept(route, Observation.Fault(Failure.Disconnected, LinkState.Offline));
                }
                active.SlotOffline = true;
            }
            else
            {
                if (active.SlotWakePending || !CanWakeSlot(route, active)) return;
                active.SlotOffline = false;
                active.SlotWakePending = true;
                var settle = TimeSpan.FromMilliseconds(450);
                var cooldown = active.SlotWakeCooldown.Remaining;
                active.WakeDelay = new(time, cooldown > settle ? cooldown : settle);
            }
        }
        Changed?.Invoke();
    }
}
