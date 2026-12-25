using PeriDock.Adapters;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using Mode = Windows.Devices.Bluetooth.GenericAttributeProfile.GattClientCharacteristicConfigurationDescriptorValue;

namespace PeriDock.Windows.Transport;

/// <summary>Standard Battery Service (180F / 2A19). No pairing, background connection or vendor writes.</summary>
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
            var failure = Failure.Unsupported;
            foreach (var (characteristic, part) in session.Characteristics)
            {
                bool readLevel = characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read);
                if (!session.Status.TryGetValue(part, out var status) ||
                    !status.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) status = null;
                if (!readLevel && status == null) continue;
                session.EnsureConnected();
                var result = await (readLevel ? characteristic : status!).ReadValueAsync(BluetoothCacheMode.Uncached)
                    .AsTask(cancellationToken).ConfigureAwait(false);
                if (result.Status != GattCommunicationStatus.Success)
                {
                    failure = Map(result.Status);
                    continue;
                }
                if (session.Decode(result.Value, part, !readLevel) is not { } cell)
                {
                    failure = Failure.InvalidReport;
                    continue;
                }
                if (readLevel && status != null)
                {
                    session.EnsureConnected();
                    var detail = await status.ReadValueAsync(BluetoothCacheMode.Uncached)
                        .AsTask(cancellationToken).ConfigureAwait(false);
                    if (detail.Status == GattCommunicationStatus.Success)
                    {
                        if (detail.Value?.Length is not (>= 3 and <= 7))
                        {
                            failure = Failure.InvalidReport;
                            continue;
                        }
                        using var reader = DataReader.FromBuffer(detail.Value);
                        byte[] bytes = new byte[detail.Value.Length];
                        reader.ReadBytes(bytes);
                        if (BatteryServiceCodec.WithStatus(cell, bytes, session.Descriptions.GetValueOrDefault(part)) is not { } combined)
                        {
                            failure = Failure.InvalidReport;
                            continue;
                        }
                        cell = combined;
                    }
                }
                cells.Add(cell);
            }
            session.EnsureConnected();
            return cells.Count != 0 ? new Observation(LinkState.Online, cells, IsSnapshot: true) :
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
            (characteristic, mode, ct) => session.ListenAsync(characteristic, mode, update, ct), cancellationToken)
            .ConfigureAwait(false);
    }

    // A single lease covers all advertised battery notifications. A partial setup cannot publish callbacks
    // or extend the polling interval while a different part is silently missing.
    internal static async ValueTask<IAsyncDisposable?> ConfigureAsync<T>(IAsyncDisposable session,
        IEnumerable<(T Characteristic, GattCharacteristicProperties Flags)> entries,
        Func<T, Mode, CancellationToken, Task<GattCommunicationStatus>> listen, CancellationToken cancellationToken)
    {
        try
        {
            bool subscribed = false;
            foreach (var (characteristic, flags) in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var mode = SubscriptionMode(flags);
                if (mode == Mode.None) continue;
                var error = Map(await listen(characteristic, mode, cancellationToken).ConfigureAwait(false));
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
            foreach (var service in session.Services)
            {
                session.EnsureConnected();
                var result = await service.GetCharacteristicsAsync(BluetoothCacheMode.Cached)
                    .AsTask(ct).ConfigureAwait(false);
                if (result.Status != GattCommunicationStatus.Success) throw new DeviceException(Map(result.Status));
                var levels = result.Characteristics.Where(c => c.Uuid == LevelId).ToArray();
                var details = result.Characteristics.Where(c => c.Uuid == StatusId).ToArray();
                foreach (var value in levels)
                {
                    string part = session.Services.Count == 1 && levels.Length == 1
                        ? Cell.Main : $"bas-{value.AttributeHandle:X4}";
                    session.Characteristics[value] = part;
                    var status = levels.Length == 1 && details.Length == 1 ? details[0] : null;
                    if (status != null) session.Status[part] = status;
                    // One subscription per component. Prefer the direct percentage;
                    // use a status indication only when the level has no notification mode.
                    var notifier = status != null && UseStatusNotifications(value.CharacteristicProperties,
                        status.CharacteristicProperties) ? status : value;
                    session.Notifiers[notifier] = part;
                }
            }
            if (session.Characteristics.Count == 0) throw new DeviceException(Failure.Unsupported);
            if (session.Characteristics.Count > Observation.MaxParts ||
                session.Characteristics.Values.Distinct(StringComparer.Ordinal).Count() != session.Characteristics.Count)
                throw new DeviceException(Failure.InvalidReport);
            if (session.Characteristics.Count > 1 || endpoint.Kind == DeviceKind.Headset)
            {
                foreach (var (characteristic, part) in session.Characteristics)
                    session.Descriptions[part] = ReadDescription(characteristic);
                session.Positions = endpoint.Kind == DeviceKind.Headset
                    ? BatteryServiceCodec.HeadsetPositions(session.Characteristics.Select(
                        e => (e.Value, session.Descriptions[e.Value], ReadLabel(e.Key))))
                    : BatteryServiceCodec.Positions(session.Descriptions.Select(e => (e.Key, e.Value)));
            }
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static bool UseStatusNotifications(GattCharacteristicProperties level, GattCharacteristicProperties status) =>
        SubscriptionMode(level) == Mode.None && SubscriptionMode(status) != Mode.None;

    internal static GattClientCharacteristicConfigurationDescriptorValue SubscriptionMode(GattCharacteristicProperties flags) =>
        flags.HasFlag(GattCharacteristicProperties.Notify) ? GattClientCharacteristicConfigurationDescriptorValue.Notify :
        flags.HasFlag(GattCharacteristicProperties.Indicate) ? GattClientCharacteristicConfigurationDescriptorValue.Indicate :
        GattClientCharacteristicConfigurationDescriptorValue.None;

    // Windows timestamps the arrival at the host. A queued event must not acquire a new measurement time.
    internal static Cell? Notification(Cell value, DateTimeOffset timestamp, TimeSpan sessionAge) =>
        timestamp > value.ReadAt || value.ReadAt - timestamp > sessionAge ? null : value with { SampledAt = timestamp };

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

    private sealed class Session(BluetoothLEDevice device, TimeProvider time) : IAsyncDisposable
    {
        public bool Headset { get; init; }
        public List<GattDeviceService> Services { get; } = [];
        public Dictionary<GattCharacteristic, string> Characteristics { get; } = [];
        public Dictionary<string, GattCharacteristic> Status { get; } = [];
        public Dictionary<GattCharacteristic, string> Notifiers { get; } = [];
        public Dictionary<string, ushort?> Descriptions { get; } = [];
        public IReadOnlyDictionary<string, BatteryPosition>? Positions { get; set; }
        private readonly List<GattCharacteristic> subscribed = [];
        private readonly long started = time.GetTimestamp();
        private Action<Observation>? callback;
        private int disposed;

        public Cell? Decode(IBuffer? buffer, string part, bool status)
        {
            if (buffer == null || (status ? buffer.Length is < 4 or > 7 : buffer.Length != 1)) return null;
            using var reader = DataReader.FromBuffer(buffer);
            var position = Positions?.GetValueOrDefault(part) ?? BatteryPosition.Unspecified;
            Cell? cell;
            if (status)
            {
                byte[] bytes = new byte[buffer.Length];
                reader.ReadBytes(bytes);
                cell = BatteryServiceCodec.ParseStatus(bytes, part, time.GetUtcNow(), position, Descriptions.GetValueOrDefault(part));
            }
            else cell = BatteryServiceCodec.Parse([reader.ReadByte()], part, time.GetUtcNow());
            if (cell == null) return null;
            // A single earbud can appear alone on a later connection. Do not let the
            // "main" aggregate or a reused attribute handle splice different histories.
            var identity = Headset ? position switch
            {
                BatteryPosition.Left => "left",
                BatteryPosition.Right => "right",
                BatteryPosition.Case => "case",
                _ => part
            } : part;
            return cell with { Position = position, Part = identity };
        }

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
            var status = await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(mode)
                .AsTask(ct).ConfigureAwait(false);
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
                if (Decode(args.CharacteristicValue, part, sender.Uuid == StatusId) is { } value &&
                    Notification(value, args.Timestamp, time.GetElapsedTime(started)) is { } notification)
                    callback?.Invoke(Observation.Report(notification));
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
