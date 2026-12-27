namespace PeriDock.Application.Services;

// Only built-in operations run inside the monitor lock. Changes from an old UI
// snapshot are applied to the live group, never stored as a whole stale record.
public sealed class DeviceEdit
{
    private readonly Func<DeviceSettings, DeviceSettings?> apply;
    private DeviceEdit(Func<DeviceSettings, DeviceSettings?> apply) => this.apply = apply;

    internal DeviceSettings? Apply(DeviceSettings live) => apply(live);

    public static DeviceEdit Color(int? rgb) => new(live => live with { TaskbarColor = rgb });
    public static DeviceEdit Icon(DeviceIcon icon) => new(live => live with { Icon = icon });
    public static DeviceEdit Taskbar(bool visible) => new(live => live with { ShowOnTaskbar = visible });
    public static DeviceEdit Pause(bool paused) => new(live => live with { Paused = paused });
    public static DeviceEdit EndSnooze(DateTimeOffset? expected) => new(live =>
        live.SnoozeUntil == expected || live.SnoozeUntil == null ? live with { SnoozeUntil = null } : null);

    public static DeviceEdit Rename(string? expected, string? name) => new(live =>
        live.Alias == expected || live.Alias == name ? live.WithAlias(name) : null);

    public static DeviceEdit Details(DeviceSettings original, DeviceSettings draft) => new(live =>
    {
        // A newer value in the same field needs confirmation. Low and critical
        // are one range, so never combine unrelated halves of two valid ranges.
        bool conflict = false;
        T Merge<T>(T before, T wanted, T current)
        {
            var eq = EqualityComparer<T>.Default;
            if (eq.Equals(before, wanted)) return current;
            if (!eq.Equals(before, current) && !eq.Equals(current, wanted)) conflict = true;
            return wanted;
        }
        var (low, critical) = Merge((original.Low, original.Critical), (draft.Low, draft.Critical), (live.Low, live.Critical));
        var updated = live with
        {
            Alias = Merge(original.Alias, draft.Alias, live.Alias),
            DriverUrl = Merge(original.DriverUrl, draft.DriverUrl, live.DriverUrl),
            Order = Merge(original.Order, draft.Order, live.Order),
            ChargeTarget = Merge(original.ChargeTarget, draft.ChargeTarget, live.ChargeTarget),
            Muted = Merge(original.Muted, draft.Muted, live.Muted),
            Low = low, Critical = critical
        };
        return conflict ? null : updated;
    });
}
