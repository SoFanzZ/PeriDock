using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // The first scan after a connection edge may precede publication of the
    // Windows battery property. Give it one chance to catch up. This never
    // retries a GATT request and leaves normal polling/backoff intact on failure.
    private void ScheduleBluetoothReview(Route route)
    {
        if (discovery is IBluetoothPropertySnapshot && route.BluetoothReviewCooldown.Due &&
            CanReviewBluetooth(route, route.Session))
            route.Session.BluetoothReview = new(time, TimeSpan.FromSeconds(3));
    }

    private bool CanReviewBluetooth(Route route, Session active) =>
        IsActive(route, active) && route.Device.IsBluetooth && route.Device.Connection == LinkState.Online &&
        !route.Device.PollSensitive && !route.Samples.HasLiveEvidence && !route.Samples.HasPendingZero &&
        route.Samples.Error is Failure.Disconnected or Failure.Cached or Failure.Timeout or Failure.Unavailable
            or Failure.Unsupported && !OtherModeActive(route);

    private readonly record struct RadioCheck(Route Route, Session Session, Endpoint Previous, long Version);

    private Task? ReviewBluetoothProperties()
    {
        if (discovery is not IBluetoothPropertySnapshot source) return null;
        List<RadioCheck>? selected = null;
        bool classic = false, lowEnergy = false;
        foreach (var route in routes.Values)
        {
            var active = route.Session;
            if (!active.BluetoothReview.Scheduled || !active.BluetoothReview.Due || active.Running) continue;
            active.BluetoothReview = default;
            if (!CanReviewBluetooth(route, active) || route.Poll.Due || !route.ReadCooldown.Due) continue;
            route.BluetoothReviewCooldown = new(time, TimeSpan.FromSeconds(30));
            (selected ??= []).Add(new(route, active, route.Device, route.UpdateNumber));
            classic |= route.Device.Link == LinkKind.Bluetooth;
            lowEnergy |= route.Device.Link == LinkKind.BluetoothLE;
        }
        return selected == null ? null :
            ReviewBluetoothAsync(source, classic, lowEnergy, selected, discoveryEpoch.Token);
    }

    private async Task ReviewBluetoothAsync(IBluetoothPropertySnapshot source, bool classic, bool lowEnergy,
        List<RadioCheck> selected, CancellationToken token)
    {
        IReadOnlyList<Endpoint> snapshot;
        try
        {
            snapshot = await source.ReadBluetoothPropertiesAsync(classic, lowEnergy, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) { Fault?.Invoke(DeviceErrors.From(ex)); return; }
        bool changed = false;
        lock (sync)
        {
            if (token.IsCancellationRequested || !inventoryReady || removedWhileScanning != null) return;
            foreach (var (route, active, previous, version) in selected)
            {
                // Any replacement, in-flight query, newer sample or normal
                // inventory snapshot supersedes this narrower observation.
                if (active.Running || route.UpdateNumber != version || !ReferenceEquals(previous, route.Device) ||
                    !CanReviewBluetooth(route, active)) continue;
                var matching = snapshot.Where(d => d.Key == previous.Key).Take(2).ToArray();
                if (matching is not [{ Connection: LinkState.Online, DiscoveryError: Failure.None,
                        SystemPercent: >= 0 and <= 100 } current] ||
                    !previous.SameHardware(current) || previous.RadioHint != current.RadioHint ||
                    current.SystemPercent == previous.SystemPercent || current.SystemPercent == OfflineLevel(route))
                    continue;
                route.Device = current;
                Accept(route, Observation.Report(new Cell(Cell.Main, current.SystemPercent, null,
                    Origin.Windows, time.GetUtcNow(), null, current.SystemCharge)));
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
    }
}
