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
