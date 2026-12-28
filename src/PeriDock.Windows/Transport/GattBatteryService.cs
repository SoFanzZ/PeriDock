using PeriDock.Adapters;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using Mode = Windows.Devices.Bluetooth.GenericAttributeProfile.GattClientCharacteristicConfigurationDescriptorValue;

namespace PeriDock.Windows.Transport;

/// <summary>Standard Battery Service (180F / 2A19 / 2BED). No pairing, background connection or vendor writes.</summary>
public sealed partial class GattBatteryService(WindowsDiscovery discovery, TimeProvider time) : IBatteryService
{
    private static readonly Guid ServiceId = new("0000180f-0000-1000-8000-00805f9b34fb");
    private static readonly Guid LevelId = new("00002a19-0000-1000-8000-00805f9b34fb");

    private static readonly Guid StatusId = new("00002bed-0000-1000-8000-00805f9b34fb");

    public async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        try
        {
            await using var session = await OpenAsync(endpoint, cancellationToken).ConfigureAwait(false);
            List<Cell> cells = [];
            List<AbsentBattery>? missing = null;
            var failure = Failure.Unsupported;
            foreach (var (part, characteristic, status) in session.Paths)
            {
                bool readLevel = characteristic?.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read) == true;
                bool readStatus = status?.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read) == true;
                var sample = await session.Component(part).ReadAsync(readLevel, readStatus, time, async useStatus =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    session.EnsureConnected();
                    var result = await (useStatus ? status! : characteristic!).ReadValueAsync(BluetoothCacheMode.Uncached)
                        .AsTask(cancellationToken).ConfigureAwait(false);
                    return (Map(result.Status), result.Status == GattCommunicationStatus.Success ? Bytes(result.Value) : []);
                }).ConfigureAwait(false);
                if (sample.Error == Failure.Disconnected)
                    return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                if (sample.Absent != null) (missing ??= []).Add(sample.Absent);
                else if (sample.Cell != null) cells.Add(sample.Cell);
                else if (failure == Failure.Unsupported || sample.Error == Failure.InvalidReport)
                    failure = sample.Error;
            }
            session.EnsureConnected();
            return cells.Count != 0 || missing != null
                ? new Observation(LinkState.Online, cells, IsSnapshot: true) { Absent = missing ?? [] } :
                Observation.Fault(failure, LinkState.Online);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return Observation.Fault(DeviceErrors.From(ex));
        }
    }

    public async ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
        CancellationToken cancellationToken)
    {
        var session = await OpenAsync(endpoint, cancellationToken).ConfigureAwait(false);
        return await ConfigureAsync(session, session.Notifiers.Keys.Select(c => (c, c.CharacteristicProperties)),
            (characteristic, mode, ct) => session.ListenAsync(characteristic, mode, update, ct), cancellationToken,
            session.OptionalStatuses.Contains)
            .ConfigureAwait(false);
    }

    // A single lease covers all advertised battery notifications. A partial setup cannot publish callbacks
    // or extend the polling interval while a different part is silently missing.
    internal static async ValueTask<IAsyncDisposable?> ConfigureAsync<T>(IAsyncDisposable session,
        IEnumerable<(T Characteristic, GattCharacteristicProperties Flags)> entries,
        Func<T, Mode, CancellationToken, Task<GattCommunicationStatus>> listen, CancellationToken cancellationToken,
        Predicate<T>? optional = null)
    {
        try
        {
            bool subscribed = false;
            foreach (var (characteristic, flags) in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var mode = SubscriptionMode(flags);
                if (mode == Mode.None) continue;
                Failure error;
                try { error = Map(await listen(characteristic, mode, cancellationToken).ConfigureAwait(false)); }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                    DeviceErrors.From(ex) == Failure.AccessDenied) { error = Failure.AccessDenied; }
                // The optional charge indication must not cost us a working level
                // subscription on devices that refuse this additional CCCD.
                if (error is Failure.AccessDenied or Failure.InvalidReport && optional?.Invoke(characteristic) == true)
                    continue;
                if (error != Failure.None) throw new DeviceException(error);
                subscribed = true;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (subscribed) return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        await session.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    private async Task<Session> OpenAsync(Endpoint endpoint, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (endpoint is not { Link: LinkKind.BluetoothLE, Connection: LinkState.Online })
            throw new DeviceException(Failure.Disconnected);
        var device = await BluetoothLEDevice.FromIdAsync(discovery.ResolveBluetooth(endpoint.Id))
            .AsTask(ct).ConfigureAwait(false) ?? throw new DeviceException(Failure.Unavailable);
        var session = new Session(device, time) { Headset = endpoint.Kind == DeviceKind.Headset };
        try
        {
            session.EnsureConnected();
            var services = await device.GetGattServicesForUuidAsync(ServiceId, BluetoothCacheMode.Cached)
                .AsTask(ct).ConfigureAwait(false);
            session.Services.AddRange(services.Services);
            if (services.Status != GattCommunicationStatus.Success) throw new DeviceException(Map(services.Status));
            if (session.Services.Count > Observation.MaxParts) throw new DeviceException(Failure.InvalidReport);
            var layout = new GattBatteryLayout<GattCharacteristic>(session.Services.Count, c => c.AttributeHandle);
            foreach (var service in session.Services)
            {
                ct.ThrowIfCancellationRequested();
                session.EnsureConnected();
                GattCharacteristicsResult result;
                try
                {
                    result = await service.GetCharacteristicsAsync(BluetoothCacheMode.Cached)
                        .AsTask(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && DeviceErrors.From(ex) == Failure.AccessDenied)
                {
                    layout.DeniedService();
                    continue;
                }
                if (result.Status == GattCommunicationStatus.AccessDenied)
                {
                    layout.DeniedService();
                    continue;
                }
                if (result.Status != GattCommunicationStatus.Success) throw new DeviceException(Map(result.Status));
                var levels = result.Characteristics.Where(c => c.Uuid == LevelId).ToArray();
                var details = result.Characteristics.Where(c => c.Uuid == StatusId).ToArray();
                layout.AddService(levels, details);
            }
            ct.ThrowIfCancellationRequested();
            layout.Validate();
            session.Prepare(layout);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static GattClientCharacteristicConfigurationDescriptorValue SubscriptionMode(GattCharacteristicProperties flags) =>
        flags.HasFlag(GattCharacteristicProperties.Notify) ? GattClientCharacteristicConfigurationDescriptorValue.Notify :
        flags.HasFlag(GattCharacteristicProperties.Indicate) ? GattClientCharacteristicConfigurationDescriptorValue.Indicate :
        GattClientCharacteristicConfigurationDescriptorValue.None;

    private static byte[] Bytes(IBuffer? buffer)
    {
        if (buffer == null || buffer.Length is < 1 or > 7) return [];
        using var reader = DataReader.FromBuffer(buffer);
        var value = new byte[buffer.Length];
        reader.ReadBytes(value);
        return value;
    }

    private static Failure Map(GattCommunicationStatus status) => status switch
    {
        GattCommunicationStatus.Success => Failure.None,
        GattCommunicationStatus.AccessDenied => Failure.AccessDenied,
        GattCommunicationStatus.Unreachable => Failure.Disconnected,
        GattCommunicationStatus.ProtocolError => Failure.InvalidReport,
        _ => Failure.Unavailable
    };

    // Inspect only metadata Windows has exposed. Do not request extra descriptor reads or infer from order.
    private static ushort? ReadDescription(GattCharacteristic level)
    {
        try
        {
            var formats = level.PresentationFormats;
            if (formats.Count != 1) return null;
            var format = formats[0];
            return BatteryServiceCodec.Description(format.Namespace == GattPresentationFormat.BluetoothSigAssignedNumbers,
                format.FormatType, format.Exponent, format.Unit, format.Description);
        }
        catch (Exception) { return null; } // Presentation is optional. Retain the attribute handle label.
    }

    // Windows exposes the cached Characteristic User Description. Do not save or
    // display arbitrary metadata; only a small list of exact roles is recognized.
    private static string? ReadLabel(GattCharacteristic characteristic)
    {
        try { return characteristic.UserDescription; }
        catch (Exception) { return null; }
    }

    private sealed class Session(BluetoothLEDevice device, TimeProvider time) : IBatteryLevelSubscription
    {
        public bool MultipleBatteries { get; private set; }
        public bool CoversAllLevels { get; private set; } = true;
        public bool Headset { get; init; }
        public List<GattDeviceService> Services { get; } = [];
        public IReadOnlyList<GattBatteryPath<GattCharacteristic>> Paths { get; private set; } = [];
        public Dictionary<GattCharacteristic, string> Notifiers { get; } = [];
        public HashSet<GattCharacteristic> OptionalStatuses { get; } = [];
        public Dictionary<string, ushort?> Descriptions { get; } = [];
        public IReadOnlyDictionary<string, BatteryPosition>? Positions { get; set; }
        private readonly List<GattCharacteristic> subscribed = [];
        private readonly long started = time.GetTimestamp();
        private Action<Observation>? callback;
        private int disposed;

        public void Prepare(GattBatteryLayout<GattCharacteristic> layout)
        {
            var paths = layout.Paths;
            MultipleBatteries = layout.Multiple;
            CoversAllLevels = layout.Complete;
            Paths = paths;
            foreach (var (part, level, status) in paths)
            {
                bool levelUpdates = level != null && SubscriptionMode(level.CharacteristicProperties) != Mode.None;
                if (levelUpdates) Notifiers.Add(level!, part);
                if (status != null && SubscriptionMode(status.CharacteristicProperties) != Mode.None)
                {
                    Notifiers.Add(status, part);
                    // A secondary indication must not disable an existing gauge.
                    if (levelUpdates || level == null && paths.Count > 1) OptionalStatuses.Add(status);
                }
                // A status indication may omit the percentage even when it is readable.
                CoversAllLevels &= levelUpdates;
            }
            if (paths.Count <= 1 && !Headset) return;
            foreach (var path in paths)
                if (path.Level != null) Descriptions[path.Part] = ReadDescription(path.Level);
            Positions = Headset
                ? BatteryServiceCodec.HeadsetRoles(paths.Select(path =>
                    (path.Part, Descriptions.GetValueOrDefault(path.Part),
                        path.Level != null ? ReadLabel(path.Level) : null,
                        path.Status != null ? ReadLabel(path.Status) : null)))
                : BatteryServiceCodec.Positions(Descriptions.Select(e => (e.Key, e.Value)));
        }

        public GattBatteryComponent Component(string part) =>
            GattBatteryComponent.From(part, Positions?.GetValueOrDefault(part) ?? BatteryPosition.Unspecified,
                Descriptions.GetValueOrDefault(part), Headset);

        public void EnsureConnected()
        {
            if (device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                throw new DeviceException(Failure.Disconnected);
        }

        public async Task<GattCommunicationStatus> ListenAsync(GattCharacteristic characteristic,
            Mode mode, Action<Observation> update, CancellationToken ct)
        {
            EnsureConnected();
            callback = update;
            characteristic.ValueChanged += OnValue;
            subscribed.Add(characteristic);
            GattCommunicationStatus status;
            try
            {
                status = await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(mode)
                    .AsTask(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && DeviceErrors.From(ex) == Failure.AccessDenied)
            {
                status = GattCommunicationStatus.AccessDenied;
            }
            if (status != GattCommunicationStatus.Success)
            {
                characteristic.ValueChanged -= OnValue;
                subscribed.Remove(characteristic);
            }
            return status;
        }

        private void OnValue(GattCharacteristic sender, GattValueChangedEventArgs args)
        {
            if (Volatile.Read(ref disposed) != 0 || !Notifiers.TryGetValue(sender, out var part)) return;
            try
            {
                EnsureConnected();
                if (Component(part).Notification(Bytes(args.CharacteristicValue), sender.Uuid == StatusId,
                    args.Timestamp, time.GetUtcNow(), time.GetElapsedTime(started)) is { } update)
                    callback?.Invoke(update);
            }
            catch (Exception) { /* Ignore a late callback during radio teardown. */ }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            callback = null;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            foreach (var characteristic in subscribed)
            {
                try
                {
                    characteristic.ValueChanged -= OnValue;
                    if (device.ConnectionStatus == BluetoothConnectionStatus.Connected && !deadline.IsCancellationRequested)
                        await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.None).AsTask(deadline.Token)
                            .WaitAsync(deadline.Token).ConfigureAwait(false);
                }
                catch (Exception) { /* Link may be gone. Always close the local service handles. */ }
            }
            foreach (var service in Services)
            {
                try { service.Dispose(); }
                catch (Exception) { /* Continue releasing the other native services. */ }
            }
            device.Dispose();
        }
    }
}
