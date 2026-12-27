using PeriDock.Core;

namespace PeriDock.Application;

public interface IUsbSearch
{
    bool BeginUsbSearch();
    void EndUsbSearch();
}

public sealed partial class DeviceMonitor : IUsbSearch
{
    // Only while the user is finding an accessory. The baseline is the set of
    // currently enumerated buses, independent of battery and wireless child state.
    private HashSet<string>? originalUsb;

    public bool BeginUsbSearch()
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady || UsbError != Failure.None) return false;
            originalUsb = PresentUsb().Select(r => r.Device.BusId).ToHashSet(StringComparer.Ordinal);
            return true;
        }
    }

    public void EndUsbSearch()
    {
        lock (sync) originalUsb = null;
    }

    private IEnumerable<Route> PresentUsb() => routes.Values.Where(r => r.Present &&
        r.Device.Link is LinkKind.Usb or LinkKind.Cable or LinkKind.Receiver or LinkKind.NearLink);

    // Called after all siblings have been reconciled. New slots and renamed
    // collections on an existing receiver must not count as new USB attachments.
    private void RecordUsbRemovals()
    {
        if (originalUsb is { Count: > 0 })
            originalUsb.IntersectWith(PresentUsb().Select(r => r.Device.BusId));
    }

    private HashSet<string>? FindUsbCards() => originalUsb is { } previous
        ? PresentUsb().Where(r => !previous.Contains(r.Device.BusId)).Select(Group).ToHashSet(StringComparer.Ordinal)
        : null;
}
