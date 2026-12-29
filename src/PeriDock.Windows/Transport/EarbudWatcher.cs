using System.Globalization;
using PeriDock.Adapters;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace PeriDock.Windows.Transport;

internal static class EarbudWatcher
{
    internal static async Task ListenAsync(Action<EarbudPacket> publish, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
        var exited = new TaskCompletionSource<Failure>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Stopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args) =>
            exited.TrySetResult(args.Error switch
            {
                BluetoothError.DisabledByPolicy or BluetoothError.ConsentRequired => Failure.AccessDenied,
                BluetoothError.ResourceInUse => Failure.Busy,
                _ => Failure.Unavailable
            });

        void Received(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            if (token.IsCancellationRequested || exited.Task.IsCompleted) return;
            try
            {
                if (args.IsAnonymous || args.BluetoothAddress is 0 or >= 0xFFFFFFFFFFFF ||
                    args.BluetoothAddressType is not (BluetoothAddressType.Public or BluetoothAddressType.Random) ||
                    Decode(args.Advertisement, args.Timestamp) is not { } report) return;
                var hint = BluetoothInventory.RadioHint(args.BluetoothAddress.ToString("X12", CultureInfo.InvariantCulture));
                if (hint != null && !token.IsCancellationRequested)
                    publish(new(hint, args.BluetoothAddressType == BluetoothAddressType.Public,
                        args.RawSignalStrengthInDBm, report));
            }
            catch (Exception e) { exited.TrySetResult(DeviceErrors.From(e)); }
        }

        watcher.Received += Received;
        try
        {
            watcher.Stopped += Stopped;
            try
            {
                token.ThrowIfCancellationRequested();
                watcher.Start();
                var reason = await exited.Task.WaitAsync(token).ConfigureAwait(false);
                throw new DeviceException(reason);
            }
            finally { watcher.Stopped -= Stopped; }
        }
        finally
        {
            watcher.Received -= Received;
            if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started) watcher.Stop();
        }
    }

    private static EarbudBroadcast? Decode(BluetoothLEAdvertisement advertisement, DateTimeOffset at)
    {
        EarbudBroadcast? selected = null;
        foreach (var entry in advertisement.GetManufacturerDataByCompanyId(0x004c))
            if (entry.Data.Length is >= 27 and <= 253 && EarbudBroadcast.Apple(Bytes(entry.Data), at) is { } apple)
            {
                if (selected != null) return null;
                selected = apple;
            }
        foreach (var entry in advertisement.GetSectionsByType(0x16))
            if (entry.Data.Length is >= 11 and <= 253 && EarbudBroadcast.FastPair(Bytes(entry.Data), at) is { } fastPair)
            {
                if (selected != null) return null;
                selected = fastPair;
            }
        return selected;
    }

    private static byte[] Bytes(IBuffer data)
    {
        using var reader = DataReader.FromBuffer(data);
        var bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }
}
