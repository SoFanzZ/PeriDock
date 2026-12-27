using PeriDock.Core;

namespace PeriDock.Application;

public static partial class DeviceAssociations
{
    // Suggestions deliberately do not participate in GroupOf or battery lookup.
    // At most one independent peer may share the physical hint, in either direction.
    public static DeviceCard? Suggest(DeviceCard selected, IEnumerable<DeviceCard> cards)
    {
        var device = selected.Device;
        if (selected.CanSplit || !selected.AllowsBinding || !Eligible(device)) return null;
        DeviceCard? other = null;
        foreach (var card in cards)
        {
            if (card.Id == selected.Id || !card.Channels.Any(c => Related(device, c.Device))) continue;
            if (other != null || card.CanSplit) return null;
            other = card;
        }
        if (other == null || !other.AllowsBinding || !Eligible(other.Device) || other.Device.Link == device.Link ||
            other.Device.Kind != device.Kind || device.Vendor != Vendor.Other && other.Device.Vendor != Vendor.Other &&
            device.Vendor != other.Device.Vendor) return null;
        if (device.IsBluetooth && other.Device.IsBluetooth && device.RadioHint != null &&
            other.Device.RadioHint != null && device.RadioHint != other.Device.RadioHint) return null;
        return other;
    }

    private static bool Eligible(Endpoint device) =>
        device.Kind is DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Headset or DeviceKind.Gamepad &&
        device.Link != LinkKind.Usb && device.ConfirmedIdentity == null &&
        (device.Key.Slot == null || device.Key.Child != null) &&
        (device.ContainerHint != null || device.RadioHint != null);

    private static bool Related(Endpoint a, Endpoint b) =>
        (a.ContainerHint is { Length: 32 } && a.ContainerHint == b.ContainerHint) ||
        (a.IsBluetooth && b.IsBluetooth && a.RadioHint is { Length: 32 } && a.RadioHint == b.RadioHint);
}
