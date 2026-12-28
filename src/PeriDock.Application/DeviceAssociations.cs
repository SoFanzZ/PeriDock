using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Application;

public static partial class DeviceAssociations
{
    // Suggestions deliberately do not participate in GroupOf or battery lookup.
    public static DeviceCard? Suggest(DeviceCard selected, IEnumerable<DeviceCard> cards) =>
        Suggest(selected, cards, out _);

    public static DeviceCard? Suggest(DeviceCard selected, IEnumerable<DeviceCard> cards, out AssociationReason reason)
    {
        reason = AssociationReason.None;
        var source = new Candidate(selected);
        if (!source.CanSuggest || source.Identity == null && !source.FromCatalogue &&
            !source.Arrived && !source.Departed && !selected.Channels.Any(c =>
                c.Device.ContainerHint != null || c.Device.RadioHint != null)) return null;
        var peers = cards.Where(c => c.Id != selected.Id).Select(c => new Candidate(c)).ToArray();
        Candidate? other = null;
        var match = AssociationReason.None;
        foreach (var peer in peers)
        {
            var evidence = Evidence(source, peer);
            if (evidence == AssociationReason.None) continue;
            if (other != null) return null;
            match = evidence;
            other = peer;
        }
        if (other == null) return null;

        // Check both sides, including hidden and offline cards. A second mouse
        // on the same transport is not a candidate, but can still make a model
        // match ambiguous. Grouped modes belong to the same candidate.
        foreach (var peer in peers)
        {
            if (peer == other) continue;
            if (Competes(source, peer) || Competes(other, peer)) return null;
        }
        reason = match;
        return other.Card;
    }

    private static AssociationReason Evidence(Candidate a, Candidate b)
    {
        if (!a.CanSuggest || !b.CanSuggest || a.Card.CanSplit && b.Card.CanSplit ||
            !a.Kinds.Overlaps(b.Kinds) || a.Links.Overlaps(b.Links) || IdentityConflict(a, b) ||
            a.Brand != Vendor.Other && b.Brand != Vendor.Other && a.Brand != b.Brand ||
            a.FromCatalogue && b.FromCatalogue && a.Model != b.Model)
            return AssociationReason.None;
        foreach (var first in a.Card.Channels)
            foreach (var second in b.Card.Channels)
            {
                if (first.Device.BusId == second.Device.BusId &&
                    (first.Device.Link == LinkKind.Receiver || second.Device.Link == LinkKind.Receiver))
                    return AssociationReason.None;
                if (first.Device.IsBluetooth && second.Device.IsBluetooth &&
                    first.Device.RadioHint != null && second.Device.RadioHint != null &&
                    first.Device.RadioHint != second.Device.RadioHint) return AssociationReason.None;
            }
        if (SharedIdentity(a, b)) return AssociationReason.PhysicalIdentity;
        if (SharesHint(a.Card, b.Card)) return AssociationReason.SystemHint;

        // A new connection may join a reviewed group, but don't propose a second
        // Bluetooth profile, two simultaneously active units, or two old records.
        if (a.Model == null || a.Model != b.Model || !a.Present && !b.Present ||
            a.Card.Online && b.Card.Online || a.Links.Any(Bluetooth) && b.Links.Any(Bluetooth))
            return AssociationReason.None;
        if (SameCatalogueModel(a, b)) return AssociationReason.KnownModel;
        return a.Arrived && b.Departed && !b.Present || b.Arrived && a.Departed && !a.Present
            ? AssociationReason.Model : AssociationReason.None;
    }

    private static bool Bluetooth(LinkKind link) => link is LinkKind.Bluetooth or LinkKind.BluetoothLE;
    private static bool IdentityConflict(Candidate a, Candidate b) =>
        a.Identity != null && b.Identity != null && a.Identity != b.Identity;
    private static bool SharedIdentity(Candidate a, Candidate b) => a.Identity != null && a.Identity == b.Identity;
    private static bool SameCatalogueModel(Candidate a, Candidate b) =>
        a.FromCatalogue && b.FromCatalogue && a.Model == b.Model;

    private static bool Competes(Candidate side, Candidate third) =>
        SharedIdentity(side, third) ||
        side.Card.Channels.Any(c => third.Card.Channels.Any(t => Related(c.Device, t.Device))) ||
        side.Model != null && third.Models.Contains(side.Model) && side.Kinds.Overlaps(third.Kinds);

    // This is a display preference only. No radio address, container, model,
    // alias or reversible pair of connection identifiers is saved.
    public static string SuggestionKey(string first, string second)
    {
        if (string.CompareOrdinal(first, second) > 0) (first, second) = (second, first);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"PeriDock/association/v1/{first.Length}/{first}{second}"))));
    }

    private static bool Eligible(Endpoint device, bool classifiedReceiver) =>
        device.Kind is DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Headset or DeviceKind.Gamepad &&
        device.Link != LinkKind.Usb && device.ConfirmedIdentity == null &&
        device.UsbMatch is not (UsbMatch.LayoutMismatch or UsbMatch.Ambiguous) &&
        device.DiscoveryError == Failure.None &&
        (device.Key.Slot == null || device.Key.Child != null ||
            classifiedReceiver && device is { Link: LinkKind.Receiver, ReceiverSlots: 0, Key.Slot: 1 });

    private static bool ValidHint(string? value) =>
        value is { Length: 32 } && value.All(char.IsAsciiHexDigit) &&
        value.Any(c => c != '0') && value.Any(c => c is not ('F' or 'f'));

    private static bool Related(Endpoint a, Endpoint b) =>
        (ValidHint(a.ContainerHint) && a.ContainerHint == b.ContainerHint) ||
        (a.IsBluetooth && b.IsBluetooth && ValidHint(a.RadioHint) && a.RadioHint == b.RadioHint);
}
