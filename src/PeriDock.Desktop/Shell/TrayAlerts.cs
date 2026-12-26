using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

// NotifyIcon reports one active balloon and does not attach a device identifier to click events.
// Do not queue alert data here. A rejected reminder will be re-evaluated against the next snapshot.
internal sealed class TrayAlerts(TimeProvider time, Func<bool> allowed, Action<Alert> show) : INotifications
{
    private PollDelay quiet;
    private PollDelay expires;
    private string? target;

    public bool MayInterrupt => quiet.Due && (target is null || expires.Due) && allowed();

    public bool TryNotify(Alert alert)
    {
        // One review can contain several parts on a single card. Recheck the slot for each part.
        if (!MayInterrupt) return false;
        target = null;
        try { show(alert); }
        catch (Exception) { return false; }

        target = alert.DeviceId;
        quiet = new(time, TimeSpan.FromSeconds(10));
        // The shell may suppress a balloon without reporting a close event.
        expires = new(time, TimeSpan.FromMinutes(1));
        return true;
    }

    public string? Finish()
    {
        var id = expires.Due ? null : target;
        target = null;
        return id;
    }
}
