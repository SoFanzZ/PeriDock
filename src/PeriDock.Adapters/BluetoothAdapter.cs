using PeriDock.Core;

namespace PeriDock.Adapters;

public sealed class BluetoothAdapter(TimeProvider time, IBatteryService? service = null,
    IEarbudBatterySource? earbuds = null) : IDeviceAdapter
{
    public string Protocol => "windows-bluetooth";
    public AdapterSource Source => AdapterSource.Bluetooth;
    public bool Matches(Endpoint endpoint) => endpoint.IsBluetooth;
    public Capability Capabilities(Endpoint endpoint) => endpoint.Link == LinkKind.BluetoothLE
        ? Capability.Percent | Capability.Notifications | Capability.MultipleCells | Capability.Power |
          Capability.Charging | (service is IFirmwareReader ? Capability.Firmware : Capability.None) :
        earbuds != null && IEarbudBatterySource.CanReceive(endpoint)
            ? Capability.Percent | Capability.MultipleCells | Capability.Charging | Capability.PassiveEarbudScan :
        endpoint.SystemCharging.HasValue && endpoint.SystemPercent is >= 0 and <= 100
            ? Capability.Percent | Capability.Charging : Capability.Percent;

    private bool CanListen(Endpoint endpoint) => earbuds != null && IEarbudBatterySource.CanRead(endpoint);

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
        long start = time.GetTimestamp();
        var primary = endpoint.Link == LinkKind.BluetoothLE && service is not null
            ? await service.ReadAsync(endpoint, cancellationToken).ConfigureAwait(false)
            : Observation.Fault(endpoint.DiscoveryError == Failure.None ? Failure.Unsupported : endpoint.DiscoveryError,
                LinkState.Online);
        // Preserve the standard service and its errors. A slow BAS read must
        // not run a three-second optional scan into the six-second deadline.
        if (!CanListen(endpoint) || primary.Error != Failure.Unsupported ||
            primary.State is LinkState.Offline or LinkState.NoResponse) return primary;
        cancellationToken.ThrowIfCancellationRequested();
        // A discovered service can be notification-only. Keep its original
        // subscription opportunity even when a broadcast yields no level.
        Observation Missing(Failure error) => Observation.Fault(error, LinkState.Online) with
        {
            DirectReadError = endpoint.Link == LinkKind.BluetoothLE && primary.State == LinkState.Online
                ? primary.Error : Failure.None
        };
        if (time.GetElapsedTime(start) > TimeSpan.FromSeconds(2)) return Missing(Failure.Unavailable);
        try
        {
            var signal = await earbuds!.ReadAsync(endpoint, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (signal is not { Cells.Count: > 0 and <= 3 })
                return Missing(Failure.Unavailable);
            var now = time.GetUtcNow();
            if (endpoint.AppleModel.HasValue && endpoint.AppleModel != signal.AppleProduct ||
                !signal.Cells.All(c => c is { IsValid: true, Source: Origin.BluetoothAdvert, Percent: not null,
                    SampledAt: { } at } && c.ReadAt <= now && now - at <= TimeSpan.FromSeconds(4) &&
                    at == signal.Cells[0].SampledAt) ||
                signal.Cells.Select(c => c.Position).Distinct().Count() != signal.Cells.Count)
                return Missing(Failure.InvalidReport);
            if (!signal.Verified)
                return Missing(Failure.Unavailable) with
                {
                    NearbyEarbuds = signal.MayPreview(endpoint) ? signal : null
                };
            return new Observation(LinkState.Online, signal.Cells, IsSnapshot: true);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // A missing local LE scanner cannot prove that a connected audio
            // device disconnected. Only the primary transport can report that.
            var reason = DeviceErrors.From(ex);
            return Missing(reason == Failure.Disconnected ? Failure.Unavailable : reason);
        }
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
