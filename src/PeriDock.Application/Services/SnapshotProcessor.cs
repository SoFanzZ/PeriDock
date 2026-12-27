namespace PeriDock.Application.Services;

// Can be called from watcher callbacks, notification handlers and the UI. At most
// one dispatcher job is outstanding. A cosmetic edit cannot mask a device change.
public sealed class PendingSnapshots
{
    private const int Presentation = 1;
    private const int Monitoring = 2;
    private int pending;

    public bool Request(SnapshotReason reason)
    {
        int flag = reason switch
        {
            SnapshotReason.Presentation => Presentation,
            SnapshotReason.Monitoring => Monitoring,
            _ => throw new ArgumentOutOfRangeException(nameof(reason))
        };
        return Interlocked.Or(ref pending, flag) == 0;
    }

    public SnapshotReason? Take() => Interlocked.Exchange(ref pending, 0) switch
    {
        0 => null,
        Presentation => SnapshotReason.Presentation,
        _ => SnapshotReason.Monitoring
    };
}

public readonly record struct MonitorSchedule(TimeSpan? ReceiverCheck, TimeSpan? Confirmation);
public readonly record struct SnapshotResult(DeviceSnapshot State, MonitorSchedule? Schedule, HistorySnapshot? HistoryWrite);

// Called by the host on the history owner's thread. No dependency on a window,
// visibility, dispatcher, shell icon or storage writer. Timers consume deadlines,
// never raw device handles. A null schedule means leave existing timers alone.
public static class SnapshotProcessor
{
    public static SnapshotResult Process(DeviceMonitor monitor, SnapshotReason reason, bool running,
        INotifications? notifications, BatteryHistory? history)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        if (reason == SnapshotReason.Presentation) return new(monitor.Capture(), null, null);
        if (reason != SnapshotReason.Monitoring) throw new ArgumentOutOfRangeException(nameof(reason));

        var frame = running && notifications != null ? monitor.ReviewReminders(notifications) : monitor.Capture();
        var archive = history != null && history.Observe(frame.Cards, frame.CapturedAt, frame.HistoryDays)
            ? history.Snapshot() : null;
        var schedule = running
            ? new MonitorSchedule(monitor.NextReceiverCheckDelay(), monitor.NextConfirmationDelay())
            : default;
        return new(frame, schedule, archive);
    }
}
