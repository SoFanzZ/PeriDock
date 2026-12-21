using PeriDock.Core;

namespace PeriDock.Application;

// Relative delays must survive corrections to the wall clock. A default delay is immediately due.
public readonly struct PollDelay(TimeProvider clock, TimeSpan interval)
{
    private readonly long start = clock.GetTimestamp();
    public static PollDelay Disabled { get; } = new(TimeProvider.System, TimeSpan.MaxValue);
    public bool Scheduled => interval > TimeSpan.Zero;
    public bool Due => !Scheduled || (interval != TimeSpan.MaxValue && clock.GetElapsedTime(start) >= interval);
}

public static class PollPolicy
{
    public static TimeSpan Next(Endpoint device, Failure error, int failures, bool subscribed)
    {
        if (device.IsBluetooth && device.Connection != LinkState.Online) return TimeSpan.MaxValue;
        if (error == Failure.Unsupported) return TimeSpan.MaxValue;
        if (error == Failure.Pending) return TimeSpan.FromSeconds(30);
        var normal = device.Kind == DeviceKind.Keyboard ? TimeSpan.FromMinutes(15) : TimeSpan.FromMinutes(3);
        if (error is Failure.None or Failure.Cached) return subscribed && normal.TotalMinutes < 8 ? TimeSpan.FromMinutes(8) : normal;
        // A receiver can stay plugged in as its mouse sleeps. Recheck the link but never force a BLE connection.
        if (device.Link == LinkKind.Receiver && error == Failure.Disconnected)
            return TimeSpan.FromMinutes(Math.Min(15, 3 * (1 << Math.Clamp(failures - 1, 0, 3))));
        var min = error is Failure.Busy or Failure.AccessDenied ? 1 : normal.TotalMinutes;
        return TimeSpan.FromMinutes(Math.Min(60, min * (1 << Math.Clamp(failures - 1, 0, 5))));
    }
}
