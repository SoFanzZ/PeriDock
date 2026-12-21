namespace PeriDock.Core;

public sealed record ScanResult(IReadOnlyList<Endpoint> Endpoints, Failure BluetoothError = Failure.None,
    Failure UsbError = Failure.None, Failure? LowEnergyError = null)
{
    public Failure CombinedBluetoothError => BluetoothError != Failure.None ? BluetoothError : LowEnergyError ?? Failure.None;
    public bool Complete => CombinedBluetoothError == Failure.None && UsbError == Failure.None;
    public Failure ErrorFor(LinkKind kind) => kind switch
    {
        LinkKind.Bluetooth => BluetoothError,
        LinkKind.BluetoothLE => LowEnergyError ?? BluetoothError,
        _ => UsbError
    };
}

// Both keys are opaque. Neither the Bluetooth association ID nor the HID path leaves the platform.
public readonly record struct DeviceRemoval(string Key, bool IsHidCollection = false)
{
    public bool Affects(Endpoint device)
    {
        if (!IsHidCollection) return device.BusId == Key;
        foreach (var item in device.Interfaces ?? [])
            if (item.HandleKey == Key) return true;
        return false;
    }
}

public interface IDiscovery : IAsyncDisposable
{
    event Action? Changed;
    event Action<DeviceRemoval>? Removed;
    Task<ScanResult> ScanAsync(CancellationToken cancellationToken);
}

// Adapter instances are stateless or keep state per channel. Subscriptions belong to the caller.
public interface IDeviceAdapter : IAsyncDisposable
{
    string Protocol { get; }
    bool Matches(Endpoint endpoint);
    Capability Capabilities(Endpoint endpoint);
    Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken);
    Task<Observation> ReadFreshAsync(Endpoint endpoint, CancellationToken cancellationToken) =>
        ReadAsync(endpoint, cancellationToken);
    Task<DeviceFeatures?> ReadFeaturesAsync(Endpoint endpoint, CancellationToken cancellationToken) =>
        Task.FromResult<DeviceFeatures?>(null);
    // Null means no notification support for this connection. Throw on failure so a manual refresh can retry.
    // Updates may arrive during setup. They are discarded unless a non-null lease is returned.
    ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
        CancellationToken cancellationToken) => ValueTask.FromResult<IAsyncDisposable?>(null);
}

public interface IFirmwareReader
{
    Task<string?> ReadFirmwareAsync(Endpoint endpoint, CancellationToken cancellationToken);
}

public interface IBatteryService
{
    Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken);
    ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
        CancellationToken cancellationToken);
}

public sealed class DeviceException(Failure reason) : Exception(reason.ToString())
{
    public Failure Reason { get; } = reason;
}

public static class DeviceErrors
{
    public static Failure From(Exception error) => error switch
    {
        DeviceException device => device.Reason,
        UnauthorizedAccessException => Failure.AccessDenied,
        TimeoutException or OperationCanceledException => Failure.Timeout,
        _ => (error.HResult & 0xffff) switch
        {
            5 => Failure.AccessDenied,
            32 or 33 or 170 => Failure.Busy,
            2 or 3 or 6 or 31 or 1167 => Failure.Disconnected,
            121 or 1460 => Failure.Timeout,
            _ => Failure.SystemError
        }
    };
}
