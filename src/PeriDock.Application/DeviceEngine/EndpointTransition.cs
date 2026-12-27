using PeriDock.Core;

namespace PeriDock.Application.DeviceEngine;

// One comparison of consecutive discoveries. Physical continuity, permission and
// validity of a pending read are separate questions. No timers, I/O or mutation.
internal readonly record struct EndpointTransition(
    bool ReviewUsbBinding, bool RevokeTrial, bool EndSession, bool RememberPrevious,
    bool ResetPoll, bool BluetoothReturning)
{
    public static EndpointTransition Compare(Endpoint previous, Endpoint device,
        bool present, bool running, bool hasSamples)
    {
        // A guard may be discovered before its dedicated collection. The ordinary
        // upgrade checks must still approve the binding. This grants no access.
        bool review = previous is { Link: LinkKind.Receiver, Label: null,
                UsbMatch: UsbMatch.LayoutMismatch or UsbMatch.Ambiguous } &&
            device.Label != null && device.Key == previous.Key && !hasSamples &&
            device.ContainerHint == previous.ContainerHint &&
            previous.Interfaces is [var oldPort, ..] && device.Interfaces is [var newPort, ..] &&
            oldPort.Vid == newPort.Vid && oldPort.Pid == newPort.Pid && oldPort.Revision == newPort.Revision;

        bool replaced = !present || previous.Name != device.Name ||
            device.IsBluetooth && (previous.Kind == DeviceKind.Headset || device.Kind == DeviceKind.Headset) &&
                !previous.SameHardware(device) ||
            previous.PreviewProtocol != device.PreviewProtocol ||
            previous.BatteryProtocol != device.BatteryProtocol || previous.UsbMatch != device.UsbMatch ||
            (device.PreviewProtocol && (previous.AutoReadCandidate != device.AutoReadCandidate ||
                previous.ContainerHint != device.ContainerHint ||
                previous.Vendor != device.Vendor || previous.Kind != device.Kind || previous.Label != device.Label ||
                previous.PollSensitive != device.PollSensitive ||
                previous.Key != device.Key || previous.SystemPercent != device.SystemPercent)) ||
            previous.ReceiverSlots != device.ReceiverSlots || previous.FixedReceiverRoles != device.FixedReceiverRoles ||
            previous.ListenOnly != device.ListenOnly ||
            previous.StandardBatteryPreview != device.StandardBatteryPreview ||
            previous.ConfirmedIdentity != device.ConfirmedIdentity ||
            !(previous.Interfaces ?? []).SequenceEqual(device.Interfaces ?? []);

        bool linkChanged = replaced || previous.Connection != device.Connection;
        bool properties = previous.SystemPercent != device.SystemPercent ||
            previous.SystemCharging != device.SystemCharging || previous.DiscoveryError != device.DiscoveryError;
        bool returning = device.IsBluetooth && device.Connection == LinkState.Online &&
            (!present || previous.Connection != LinkState.Online);
        // In-flight Windows reads still refer to the previous discovery snapshot.
        return new(review, replaced, linkChanged || (running && properties),
            !linkChanged || device.SystemPercent == null, properties, returning);
    }
}
