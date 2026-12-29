using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private bool CanConfirm(Route route) => !route.ActivityOnly && !route.PushOnly &&
        route.Samples.NeedsWakeConfirmation && route.Present && route.Poll.Scheduled &&
        route.Device is { ListenOnly: false, Link: LinkKind.Cable or LinkKind.Receiver } &&
        (!route.Device.PreviewProtocol || route.PreviewEnabled) &&
        route.Session.Adapter != null && route.Session.Subscription == null && !Paused(route);

    public TimeSpan? NextConfirmationDelay()
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady) return null;
            TimeSpan? next = null;
            foreach (var route in routes.Values)
            {
                if (!CanConfirm(route)) continue;
                var delay = route.Poll.Remaining;
                var protection = route.ReadCooldown.Remaining;
                if (protection > delay) delay = protection;
                // A read may publish Changed just before releasing its running flag.
                if (route.Session.Running && delay < TimeSpan.FromMilliseconds(250))
                    delay = TimeSpan.FromMilliseconds(250);
                if (next == null || delay < next) next = delay;
            }
            return next;
        }
    }

    public Task ConfirmPendingAsync()
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady || removedWhileScanning != null) return Task.CompletedTask;
            List<Task>? jobs = null;
            foreach (var route in routes.Values)
            {
                if (!CanConfirm(route) || route.Session.Running || !route.Poll.Due || !route.ReadCooldown.Due ||
                    route.Session.Adapter is not { } adapter) continue;
                (jobs ??= []).Add(StartRead(route, adapter, fresh: true, prior: null));
            }
            return jobs == null ? Task.CompletedTask : Task.WhenAll(jobs);
        }
    }
}
