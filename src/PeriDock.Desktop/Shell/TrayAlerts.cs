using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

// NotifyIcon reports one active balloon and does not attach a device identifier to click events.
// Do not queue alert data here. A rejected reminder will be re-evaluated against the next snapshot.
internal sealed class TrayAlerts(TimeProvider time, Func<bool> allowed, Action<Alert> show) : INotifications
{
    private PollDelay quiet;
    private PollDelay expires;
    private string? target;
    private PollDelay testCooldown;
    private PollDelay uncertain;
    private bool ambiguous;

    public bool MayInterrupt => quiet.Due && (target is null || expires.Due) && allowed();

    public bool TryNotify(Alert alert)
    {
        // One review can contain several parts on a single card. Recheck the slot for each part.
        if (!MayInterrupt) return false;
        bool overlap = !uncertain.Due || target != null && target != alert.DeviceId;
        try { show(alert); }
        catch (Exception) { return false; }

        // A timed-out balloon may still generate a late click. A later device
        // must not be opened on the strength of that untagged event.
        ambiguous = overlap;
        if (overlap && uncertain.Due) uncertain = new(time, TimeSpan.FromMinutes(2));
        target = alert.DeviceId;
        quiet = new(time, TimeSpan.FromSeconds(10));
        // The shell may suppress a balloon without reporting a close event.
        expires = new(time, TimeSpan.FromMinutes(1));
        return true;
    }

    public bool TryTest(Action showTest)
    {
        if (!testCooldown.Due || !MayInterrupt) return false;
        try { showTest(); }
        catch (Exception) { return false; }
        // Do not reserve a notification slot or consume a real low-battery latch.
        testCooldown = new(time, TimeSpan.FromSeconds(15));
        uncertain = new(time, TimeSpan.FromMinutes(2));
        return true;
    }

    public string? Finish(bool closed = false)
    {
        var id = expires.Due || ambiguous || closed ? null : target;
        if (closed && target != null) uncertain = new(time, TimeSpan.FromMinutes(2));
        target = null;
        ambiguous = false;
        return id;
    }
}
