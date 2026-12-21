using PeriDock.Adapters;
using PeriDock.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace PeriDock.Windows.Transport;

public sealed partial class GattBatteryService : IFirmwareReader
{
    private static readonly Guid InformationId = new("0000180a-0000-1000-8000-00805f9b34fb");
    private static readonly Guid FirmwareId = new("00002a26-0000-1000-8000-00805f9b34fb");

    public async Task<string?> ReadFirmwareAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (endpoint is not { Link: LinkKind.BluetoothLE, Connection: LinkState.Online })
            throw new DeviceException(Failure.Disconnected);
        var device = await BluetoothLEDevice.FromIdAsync(discovery.ResolveBluetooth(endpoint.Id))
            .AsTask(cancellationToken).ConfigureAwait(false) ?? throw new DeviceException(Failure.Unavailable);
        await using var session = new Session(device, time);
        session.EnsureConnected();
        var services = await device.GetGattServicesForUuidAsync(InformationId, BluetoothCacheMode.Cached)
            .AsTask(cancellationToken).ConfigureAwait(false);
        session.Services.AddRange(services.Services);
        if (services.Status != GattCommunicationStatus.Success) throw new DeviceException(Map(services.Status));
        if (session.Services.Count != 1) return null;

        session.EnsureConnected();
        var result = await session.Services[0].GetCharacteristicsForUuidAsync(FirmwareId, BluetoothCacheMode.Cached)
            .AsTask(cancellationToken).ConfigureAwait(false);
        if (result.Status != GattCommunicationStatus.Success) throw new DeviceException(Map(result.Status));
        if (result.Characteristics.Count != 1) return null;
        var characteristic = result.Characteristics[0];
        if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) return null;
        session.EnsureConnected();
        var value = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached)
            .AsTask(cancellationToken).ConfigureAwait(false);
        if (value.Status != GattCommunicationStatus.Success) throw new DeviceException(Map(value.Status));
        session.EnsureConnected();
        if (value.Value?.Length is not (>= 1 and <= 128)) throw new DeviceException(Failure.InvalidReport);
        using var reader = DataReader.FromBuffer(value.Value);
        var bytes = new byte[value.Value.Length];
        reader.ReadBytes(bytes);
        return FirmwareRevision.Decode(bytes) ?? throw new DeviceException(Failure.InvalidReport);
    }
}
