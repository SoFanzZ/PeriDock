using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed class GamepadBatteryAdapter(WindowsDiscovery discovery, TimeProvider time) : IDeviceAdapter
{
    public string Protocol => "windows-gamepad";
    public AdapterSource Source => AdapterSource.WindowsGamepad;
    public bool Matches(Endpoint endpoint) => endpoint.IsSystemGamepad && endpoint.Kind == DeviceKind.Gamepad;
    public Capability Capabilities(Endpoint endpoint) => Matches(endpoint)
        ? Capability.Percent | Capability.Tier | Capability.Charging | Capability.Power : Capability.None;

    public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Matches(endpoint) ? discovery.ReadGamepad(endpoint, time, cancellationToken)
            : Observation.Fault(Failure.Unsupported));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
