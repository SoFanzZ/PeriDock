using PeriDock.Core;
using PeriDock.Adapters.Hid;

namespace PeriDock.Adapters;

// This adapter consumes a discovery snapshot. It has no HID transport or device handle.
public sealed class UsbPropertyAdapter(TimeProvider time) : IDeviceAdapter
{
    public string Protocol => "windows-usb-property";
    public AdapterSource Source => AdapterSource.WindowsUsbProperty;
    public bool Matches(Endpoint endpoint) => endpoint is
        { Link: LinkKind.Usb or LinkKind.Cable, Connection: LinkState.Online, PreviewProtocol: false,
          Key.Slot: null, UsbProperty: UsbBatteryProperty.NotUsed or UsbBatteryProperty.Available,
          SystemPercent: >= 0 and <= 100, DiscoveryError: Failure.None } &&
        (endpoint.Kind is DeviceKind.Keyboard or DeviceKind.Mouse or DeviceKind.Headset or DeviceKind.Gamepad ||
            StandardBatteryAdapter.HasStandaloneGauge(endpoint));
    Capability IDeviceAdapter.Describe(Endpoint endpoint) => Capabilities(endpoint);
    public Capability Capabilities(Endpoint endpoint) => !Matches(endpoint) ? Capability.None :
        endpoint.SystemCharging.HasValue ? Capability.Percent | Capability.Charging : Capability.Percent;

    public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Matches(endpoint)
            ? Observation.Report(new Cell(Cell.Main, endpoint.SystemPercent, null, Origin.Windows, time.GetUtcNow(), null,
                endpoint.SystemCharge))
            : Observation.Fault(Failure.Unsupported));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
