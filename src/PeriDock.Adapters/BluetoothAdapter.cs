using PeriDock.Core;

namespace PeriDock.Adapters;

public sealed class BluetoothAdapter(TimeProvider time, IBatteryService? service = null) : IDeviceAdapter
{
    public string Protocol => "windows-bluetooth";
    public bool Matches(Endpoint endpoint) => endpoint.IsBluetooth;
    public Capability Capabilities(Endpoint endpoint) => endpoint.Link == LinkKind.BluetoothLE
        ? Capability.Percent | Capability.Notifications | Capability.MultipleCells | Capability.Power |
          Capability.Charging | (service is IFirmwareReader ? Capability.Firmware : Capability.None) :
        endpoint.SystemCharging.HasValue && endpoint.SystemPercent is >= 0 and <= 100
            ? Capability.Percent | Capability.Charging : Capability.Percent;

    public async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Matches(endpoint)) return Observation.Fault(Failure.Unsupported);
        if (endpoint.Connection != LinkState.Online)
            return Observation.Fault(endpoint.Connection == LinkState.Offline ? Failure.Disconnected : Failure.Unavailable,
                endpoint.Connection);
        if (endpoint is { SystemPercent: >= 0 and <= 100, DiscoveryError: Failure.None })
            return Observation.Report(new Cell(Cell.Main, endpoint.SystemPercent, null, Origin.Windows, time.GetUtcNow(), null,
                endpoint.SystemCharge));
        if (endpoint.Link == LinkKind.BluetoothLE && service is not null)
            return await service.ReadAsync(endpoint, cancellationToken).ConfigureAwait(false);
        return Observation.Fault(endpoint.DiscoveryError == Failure.None ? Failure.Unsupported : endpoint.DiscoveryError,
            LinkState.Online);
    }

    public async Task<Observation> ReadFreshAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        if (endpoint is { Link: LinkKind.BluetoothLE, Connection: LinkState.Online, SystemPercent: >= 0 and <= 100,
                DiscoveryError: Failure.None } && service != null)
        {
            var direct = await service.ReadAsync(endpoint, cancellationToken).ConfigureAwait(false);
            // Windows can report a level without granting access to the Battery Service.
            // Preserve its origin and the monitor's normal stale/offline evidence checks.
            if (direct.State is LinkState.Offline or LinkState.NoResponse ||
                direct.Error is not (Failure.Unsupported or Failure.AccessDenied)) return direct;
            var system = await ReadAsync(endpoint, cancellationToken).ConfigureAwait(false);
            return system with { DirectReadError = direct.Error };
        }
        return await ReadAsync(endpoint, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DeviceFeatures?> ReadFeaturesAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (service is not IFirmwareReader information || endpoint is not { Link: LinkKind.BluetoothLE, Connection: LinkState.Online }) return null;
        var firmware = await information.ReadFirmwareAsync(endpoint, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(firmware) ? null : new DeviceFeatures(Firmware: firmware);
    }

    public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken cancellationToken) =>
        endpoint is { Link: LinkKind.BluetoothLE, Connection: LinkState.Online } && service is not null
            ? service.SubscribeAsync(endpoint, update, cancellationToken)
            : ValueTask.FromResult<IAsyncDisposable?>(null);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
