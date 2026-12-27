using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    public bool RestoreLocal(LocalRestore preview, SettingsWriter writer, Action<byte[], bool>? stageRollback)
    {
        lock (sync)
        {
            if (disposed || preview.Apply(preferences) is not { } candidate) return false;
            if (stageRollback != null && !preview.ChangesProfile) return true;
            // Never overwrite the active rollback. Even if the process exits
            // between these writes, settings.json names a complete, flushed file.
            if (stageRollback != null)
            {
                bool alternate = preferences.AlternateRollback != true;
                stageRollback(LocalRestore.Capture(preferences, time.GetUtcNow()), alternate);
                candidate = candidate with { AlternateRollback = alternate };
            }
            if (candidate.Alerts.Count > Preferences.AlertLimit)
            {
                // Membership changes can expand one card-level latch into two.
                // Keep the mapped owners even if their devices are unplugged.
                var restored = preferences.BoundAlerts.Keys.Concat(candidate.BoundAlerts.Keys)
                    .Select(key => key[..key.IndexOf('/')])
                    .Select(channel => candidate.Groups.GetValueOrDefault(channel, channel));
                PruneInactiveAlerts(keep: restored, candidate: candidate);
            }
            writer.SaveImport(candidate);

            var previous = preferences;
            preferences = candidate;
            lastBinding = null;
            chargeReminders.Reset();
            foreach (var route in routes.Values)
            {
                var oldGroup = DeviceLayout.GroupOf(route.Device, previous);
                var nextGroup = Group(route);
                if (!route.PreviewEnabled && nextGroup == oldGroup &&
                    previous.For(oldGroup).Paused == preferences.For(nextGroup).Paused) continue;
                route.StopTrial(PreviewStop.Pause);
                ResetAfterBinding(route);
            }
        }
        Changed?.Invoke();
        return true;
    }
}
