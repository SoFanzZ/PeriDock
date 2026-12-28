using PeriDock.Application;

namespace PeriDock.Desktop.ViewModels;

internal enum InspectionKind { NearbyEarbuds, Firmware }

internal readonly record struct InspectionIntent(InspectionKind Kind, string Id, ChannelView Channel)
{
    public bool Matches(DeviceCard current) => current.Id == Id && current.Online && !current.Paused &&
        current.Active.Discovered && !current.Active.BusReleased && current.Active.SameConnection(Channel) &&
        current.Device.SameHardware(Channel.Device);
}

public sealed partial class PanelViewModel
{
    internal event Action<InspectionIntent>? InspectionRequested;

    private void Inspect(InspectionKind kind, object? parameter)
    {
        if (parameter is not DeviceRow row || !ReferenceEquals(row, Selected)) return;
        if (kind == InspectionKind.NearbyEarbuds && earbudPreview != null)
        {
            CloseEarbudPreview();
            return;
        }
        if (kind == InspectionKind.NearbyEarbuds ? !row.CanInspectEarbuds : !row.CanReadFirmware) return;
        var intent = new InspectionIntent(kind, row.Id, row.Card.Active);
        if (intent.Matches(row.Card)) InspectionRequested?.Invoke(intent);
    }
}
