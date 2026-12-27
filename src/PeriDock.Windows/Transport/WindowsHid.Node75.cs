using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid
{
    // PeriDock.Probe alone invokes this method. No periodic scheduling, fallback
    // offsets, arbitrary requests or forwarding of raw input to the caller.
    internal async Task<Node75Evidence> ListenNode75Async(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        void StopOnRemoval(DeviceRemoval item)
        {
            if (!item.IsHidCollection) return;
            try { lifetime.Cancel(); }
            catch (ObjectDisposedException) { /* Callback already in flight when unsubscribed. */ }
        }
        discovery.Removed += StopOnRemoval;
        try
        {
            // Only enumerate USB metadata. Skip the BLE property cache altogether.
            var paths = new Dictionary<string, string>();
            var all = HidInventory.Enumerate(paths, lifetime.Token);
            var receivers = all.Where(d => d.Interfaces?.Any(i => i is { Vid: 0x19f5, Pid: 0x2620 }) == true).ToArray();
            if (receivers.Length != 1 || Node75Check.Select(receivers[0]) is not { } port ||
                !paths.TryGetValue(port.HandleKey, out var path)) throw new DeviceException(Failure.Unsupported);
            var device = receivers[0];
            using var claim = Claim(device);
            using (var descriptor = OpenChecked(path, port, device.Name, metadataOnly: true))
                if (!NativeDevices.IsNode75Status(descriptor)) throw new DeviceException(Failure.Unsupported);
            lifetime.Token.ThrowIfCancellationRequested();
            using var handle = OpenChecked(path, port, device.Name, readOnly: true);
            if (!NativeDevices.IsNode75Status(handle)) throw new DeviceException(Failure.Unsupported);
            await using var stream = new FileStream(handle, FileAccess.Read, 1, isAsync: true);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                return await InspectNode75Async(stream, () => discovery.HidWatchReady, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
            {
                if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
                return new(Node75Result.Silent);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Disconnected);
        }
        finally { discovery.Removed -= StopOnRemoval; }
    }

    internal static async Task<Node75Evidence> InspectNode75Async(Stream stream, Func<bool> ready, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ready()) throw new DeviceException(Failure.PreviewDisabled);
        var buffer = new byte[65];
        int size = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!ready()) throw new DeviceException(Failure.PreviewDisabled);
        if (size != buffer.Length)
            throw new DeviceException(size == 0 ? Failure.Disconnected : Failure.InvalidReport);
        return Node75Check.Inspect(buffer);
    }
}
