using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Passive, opt-in diagnostic only. No path from this evidence to a Cell, a
// connected state, or a notification. The 0043 receiver rejected GetBase.
internal enum Node75Result { Silent, Unrecognized, LinkEvent, PushCandidate }
internal readonly record struct Node75Evidence(Node75Result Result, int? Candidate = null);

internal static class Node75Check
{
    internal static HidInterface? Select(Endpoint device)
    {
        if (device is not { Link: LinkKind.Receiver, Key: { Slot: 1, Child: null }, Vendor: Vendor.NuPhy, Kind: DeviceKind.Keyboard,
                Label: NuPhyReceiver.Node75Model, UsbMatch: UsbMatch.IdentificationOnly,
                Connection: LinkState.Unknown, DiscoveryError: Failure.None, PreviewProtocol: false,
                ReceiverSlots: 0, StandardBatteryPreview: false, Interfaces: { } ports } ||
            !string.Equals(device.Name, NuPhyReceiver.Node75Product, StringComparison.OrdinalIgnoreCase) ||
            !NuPhyReceiver.CompleteLayout(ports) ||
            !ports.All(p => p is { Vid: 0x19f5, Pid: 0x2620, Revision: 0x0043,
                BatteryFeature: null, DedicatedReport: null or 0 })) return null;
        return ports.Single(p => p.Interface == 3);
    }

    // A different NuPhy family documents these events. Even an exact match is
    // only a lead until a real Node 75 reports a level and disconnects reliably.
    internal static Node75Evidence Inspect(ReadOnlySpan<byte> frame)
    {
        if (frame.Length == 65 && frame.StartsWith((ReadOnlySpan<byte>)[0, 0xfa, 0xfb]) && frame[4] == 0)
        {
            if (frame[3] == 6 && !frame[5..].ContainsAnyExcept((byte)0))
                return new(Node75Result.LinkEvent);
            if (frame[3] == 7 && frame[5] <= 4 && frame[6] is > 0 and <= 100 &&
                !frame[7..].ContainsAnyExcept((byte)0))
                return new(Node75Result.PushCandidate, frame[6]);
        }
        return new(Node75Result.Unrecognized);
    }
}
