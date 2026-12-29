namespace PeriDock.Core;

public sealed record ScanResult(IReadOnlyList<Endpoint> Endpoints, Failure BluetoothError = Failure.None,
    Failure UsbError = Failure.None, Failure? LowEnergyError = null)
{
    public Failure CombinedBluetoothError => BluetoothError != Failure.None ? BluetoothError : LowEnergyError ?? Failure.None;
    public Failure GamepadError { get; init; }
    public bool Complete => CombinedBluetoothError == Failure.None && UsbError == Failure.None && GamepadError == Failure.None;
    public Failure ErrorFor(LinkKind kind) => kind switch
    {
        LinkKind.Bluetooth => BluetoothError,
        LinkKind.BluetoothLE => LowEnergyError ?? BluetoothError,
        LinkKind.GamepadWired or LinkKind.GamepadWireless => GamepadError,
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

public interface IGamepadDiscovery
{
    bool GamepadsEnabled { get; set; }
}

// The observer is shared by explicitly selected slots on one physical receiver.
// A link hint is neither a battery reading nor evidence of the child's identity.
public readonly record struct ReceiverSlotLink(int Slot, bool Online);

public interface IReceiverSlotEvents
{
    IAsyncDisposable? ListenForSlotLinks(Endpoint receiver, Action<ReceiverSlotLink> publish,
        CancellationToken cancellationToken);
}

// An explicit positive connection update, identified by the same opaque bus
// key as DeviceRemoval. The following scan still has to confirm the route.
public interface IBluetoothConnectionEvents
{
    event Action<string>? BluetoothConnected;
}

// A one-off Windows property snapshot, never a GATT connection or a transport scan.
public interface IBluetoothPropertySnapshot
{
    Task<IReadOnlyList<Endpoint>> ReadBluetoothPropertiesAsync(bool classic, bool lowEnergy,
        CancellationToken cancellationToken);
}

// Adapter instances are stateless or keep state per channel. Subscriptions belong to the caller.
// Closed set of built-in evidence sources. A match describes capability only.
// This is an internal product boundary, never a third-party execution contract.
public enum AdapterSource { Fallback, WindowsUsbProperty, Bluetooth, WindowsGamepad, StandardHid, CatalogHid }

public interface IDeviceAdapter : IAsyncDisposable
{
    string Protocol { get; }
    AdapterSource Source => AdapterSource.Fallback;
    // Descriptor-only, side-effect free. The monitor evaluates these outside its state lock.
    bool Matches(Endpoint endpoint);
    Capability Capabilities(Endpoint endpoint);
    // Adapters which validate the full descriptor in Capabilities can do this
    // in one pass. Never cache the hardware target across admission or I/O.
    Capability Describe(Endpoint endpoint) => Matches(endpoint) ? Capabilities(endpoint) : Capability.None;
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

// A validated receiver may report a child link independently of battery status.
// An unchanged link is not a new sample. No button or pointer input is involved.
public readonly record struct ReceiverLink(bool Online, string? Binding = null);

public interface IReceiverLinkReader
{
    Task<Observation?> ReadLinkChangeAsync(Endpoint endpoint, ReceiverLink? previous, CancellationToken token);
}

public interface IFirmwareReader
{
    Task<string?> ReadFirmwareAsync(Endpoint endpoint, CancellationToken cancellationToken);
}

// A passive HID input pipe can end independently of plug-and-play discovery.
// Completion reports terminal I/O failures, distinct from a sleeping accessory.
public interface IStatusSubscription : IAsyncDisposable
{
    Task<Failure> Completion { get; }
}

// Coverage is known from the discovered BAS characteristics even before
// every component has delivered its first valid measurement.
public interface IBatteryLevelSubscription : IAsyncDisposable
{
    bool MultipleBatteries { get; }
    bool CoversAllLevels { get; }
}

public interface IBatteryService
{
    Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken);
    ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
        CancellationToken cancellationToken);
}

// Stages describe only the operation that failed, never a path, handle or report payload.
public enum ReadStage
{
    Unknown, Selection, InterfacePath, Open, ReportLayout, Send, Receive, Echo, Decode, Subscription, Complete,
    SoftwareConflict, DeviceRejected
}

public sealed class DeviceException(Failure reason) : Exception(reason.ToString())
{
    public Failure Reason { get; } = reason;
    public ReadStage Stage { get; init; }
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
