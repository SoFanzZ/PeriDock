using PeriDock.Core;

namespace PeriDock.Application;

public static class PollPolicy
{
    public static TimeSpan Next(Endpoint device, Failure error, int failures, bool subscribed)
    {
        if (device.IsBluetooth && device.Connection != LinkState.Online) return TimeSpan.MaxValue;
        if (error == Failure.Unsupported) return TimeSpan.MaxValue;
        if (error == Failure.Pending) return TimeSpan.FromSeconds(30);
        var normal = device.Kind == DeviceKind.Keyboard ? TimeSpan.FromMinutes(15) : TimeSpan.FromMinutes(3);
        if (error == Failure.None) return subscribed ? TimeSpan.FromMinutes(8) : normal;
        var min = error is Failure.Busy or Failure.AccessDenied ? 1 : normal.TotalMinutes;
        return TimeSpan.FromMinutes(Math.Min(60, min * (1 << Math.Clamp(failures - 1, 0, 5))));
    }
}
