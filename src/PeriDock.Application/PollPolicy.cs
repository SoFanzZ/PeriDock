using PeriDock.Core;

namespace PeriDock.Application;

// Relative delays must survive corrections to the wall clock. A default delay is immediately due.
public readonly struct PollDelay(TimeProvider clock, TimeSpan interval)
{
    private readonly long start = clock.GetTimestamp();
    public static PollDelay Disabled { get; } = new(TimeProvider.System, TimeSpan.MaxValue);
    public bool Scheduled => interval > TimeSpan.Zero;
    public bool Due => !Scheduled || (interval != TimeSpan.MaxValue && clock.GetElapsedTime(start) >= interval);
    internal TimeSpan Remaining
    {
        get
        {
            if (!Scheduled) return TimeSpan.Zero;
            if (interval == TimeSpan.MaxValue) return interval;
            var elapsed = clock.GetElapsedTime(start);
            return elapsed >= interval ? TimeSpan.Zero : interval - elapsed;
        }
    }
}

public static class PollPolicy
{
    internal static bool SlowRadioHeadset(Endpoint device) =>
        device is { Kind: DeviceKind.Headset, PollSensitive: true,
            BatteryProtocol: "HecateRadio" or "BlkRadio" or "XiberiaRadio" or "QuantumRadio" or "AstroBase" or
                "QuantumLegacy" or "CloudFlight" or "CloudAlpha2" or "CloudAlpha" };

    public static TimeSpan Next(Endpoint device, Failure error, int failures, bool subscribed)
    {
        if (device.IsBluetooth && device.Connection != LinkState.Online) return TimeSpan.MaxValue;
        if (error == Failure.Unsupported) return TimeSpan.MaxValue;
        if (SlowRadioHeadset(device))
            return TimeSpan.FromMinutes(Math.Min(60, 10 * (1 << Math.Clamp(failures - 1, 0, 3))));
        // Leave a quiet window beyond the 30-minute idle timer of certain keyboards.
        // Stay inside the 35-minute expiry of a successfully measured keyboard level.
        var normal = TimeSpan.FromMinutes(device.Kind != DeviceKind.Keyboard ? 3 : device.PollSensitive ? 32 : 15);
        // A receiver with an empty battery field may be reporting an idle child.
        // Do not turn missing data into a faster poll than a valid reading.
        if (device.Link == LinkKind.Receiver && device.PollSensitive && device.Kind == DeviceKind.Keyboard &&
            error is Failure.Pending or Failure.Disconnected) return normal;
        if (error == Failure.Pending)
            return device is { Link: LinkKind.Cable, AutoReadCandidate: true } ||
                device.Link is LinkKind.Receiver or LinkKind.NearLink && (device.PollSensitive ||
                device.AutomaticTrigger == AutomaticReadTrigger.Activity || device.BatteryProtocol == "RazerFeature")
                ? normal : TimeSpan.FromSeconds(30);
        if (error is Failure.None or Failure.Cached) return subscribed && normal.TotalMinutes < 8 ? TimeSpan.FromMinutes(8) : normal;
        // A receiver can stay plugged in as its mouse sleeps. Recheck the link but never force a BLE connection.
        if (device.Link == LinkKind.Receiver && error == Failure.Disconnected)
            return TimeSpan.FromMinutes(Math.Min(15, 3 * (1 << Math.Clamp(failures - 1, 0, 3))));
        var min = error is Failure.Busy or Failure.AccessDenied ? 1 : normal.TotalMinutes;
        return TimeSpan.FromMinutes(Math.Min(60, min * (1 << Math.Clamp(failures - 1, 0, 5))));
    }
}
