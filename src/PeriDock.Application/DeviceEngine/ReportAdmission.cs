using PeriDock.Core;

namespace PeriDock.Application.DeviceEngine;

// Validate the completed payload before it can change a receiver owner, a
// polling schedule or a persisted reading. A transport failure may still
// carry legitimate link metadata for a later wake check.
internal static class ReportAdmission
{
    internal static Observation Validate(Endpoint endpoint, Observation report, DateTimeOffset now)
    {
        if (report.Cells == null || report.Absent == null ||
            report.Absent.Count != 0 && endpoint.Link != LinkKind.BluetoothLE)
            return Observation.Fault(Failure.InvalidReport);
        if (report.State != LinkState.Online || report.Error != Failure.None) return report;
        if (!report.IsValidUpdate(now) || report.ReportedKind is { } kind && !Enum.IsDefined(kind))
            return Observation.Fault(Failure.InvalidReport);

        if (report.RadioLink is { } link && (!link.Online || link.Binding != report.BindingToken))
            return Observation.Fault(Failure.InvalidReport);
        // A slot number or a cached child on its own is never proof of
        // ownership. Require the HID++ reader to confirm it on every update.
        if (endpoint is { Link: LinkKind.Receiver, BatteryProtocol: "HidPlus", ReceiverSlots: >= 2,
            FixedReceiverRoles: false } && (report.BindingToken is not { Length: 32 } token ||
            token.All(c => c == '0') || token.All(c => c is 'f' or 'F')))
            return Observation.Fault(Failure.InvalidReport);
        if (report.BindingToken is { } child &&
            (endpoint.Link != LinkKind.Receiver || !endpoint.Key.Slot.HasValue || endpoint.FixedReceiverRoles ||
                child.Length != 32 || !child.All(char.IsAsciiHexDigit) || report.ConfirmAfterWake ||
                report.Cells is not [{ Source: Origin.VendorHid }, ..]))
            return Observation.Fault(Failure.InvalidReport);
        return report;
    }
}
