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

        // A public channel key may be reused after a hot swap. Evaluate physical
        // continuity for all transports, including non-preview and passive routes.
        bool replaced = !present || !previous.SameHardware(device) ||
            previous.PreviewProtocol != device.PreviewProtocol || previous.UsbMatch != device.UsbMatch ||
            previous.Method != device.Method || previous.PollSensitive != device.PollSensitive ||
            previous.AutomaticTrigger != device.AutomaticTrigger ||
            previous.UsbProperty != device.UsbProperty || previous.DiscoveryError != device.DiscoveryError ||
            previous.ListenOnly != device.ListenOnly || previous.StandardBatteryPreview != device.StandardBatteryPreview ||
            (device.PreviewProtocol && (previous.AutoReadCandidate != device.AutoReadCandidate ||
                previous.SystemPercent != device.SystemPercent));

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
