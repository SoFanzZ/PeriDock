using System.Security.Cryptography;
using System.Text;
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
        var snapshot = cards as IReadOnlyCollection<DeviceCard> ?? cards.ToArray();
        DeviceCard? other = null;
        foreach (var card in snapshot)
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
        // A cable can share one Bluetooth endpoint's container while the
        // endpoint shares a radio address with a third card. Reject both ways.
        if (snapshot.Any(c => c.Id != selected.Id && c.Id != other.Id &&
            c.Channels.Any(mode => Related(other.Device, mode.Device)))) return null;
        return other;
    }

    // This is a display preference only. No radio address, container, model,
    // alias or reversible pair of connection identifiers is saved.
    public static string SuggestionKey(string first, string second)
    {
        if (string.CompareOrdinal(first, second) > 0) (first, second) = (second, first);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"PeriDock/association/v1/{first.Length}/{first}{second}"))));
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
