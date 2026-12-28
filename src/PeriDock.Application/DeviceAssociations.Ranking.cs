using System.Text;
using System.Text.RegularExpressions;
using PeriDock.Core;

namespace PeriDock.Application;

// Confirmation applies only to the two reviewed cards and their identified device types.
// Choosing whose settings to keep may reverse the order of the cards at commit time.
public sealed class BindingConflict
{
    private readonly string firstId, secondId;
    public IReadOnlySet<DeviceKind> First { get; }
    public IReadOnlySet<DeviceKind> Second { get; }

    internal BindingConflict(string first, IReadOnlySet<DeviceKind> a, string second, IReadOnlySet<DeviceKind> b) =>
        (firstId, First, secondId, Second) = (first, a, second, b);

    public bool Matches(BindingConflict? other) => other != null &&
        (firstId == other.firstId && secondId == other.secondId && First.SetEquals(other.First) && Second.SetEquals(other.Second) ||
         firstId == other.secondId && secondId == other.firstId && First.SetEquals(other.Second) && Second.SetEquals(other.First));
}

public enum AssociationReason { None, SimilarTitle, Model, SystemHint, DifferentBrand, DifferentKind, PhysicalIdentity, KnownModel }
public sealed record AssociationCandidate(DeviceCard Card, AssociationReason Reason);

public static partial class DeviceAssociations
{
    // Picker order only. Names and aliases can be shared by many physical devices.
    public static IReadOnlyList<DeviceCard> RankCandidates(DeviceCard selected, IEnumerable<DeviceCard> cards) =>
        ExplainCandidates(selected, cards).Select(c => c.Card).ToArray();

    public static IReadOnlyList<AssociationCandidate> ExplainCandidates(DeviceCard selected, IEnumerable<DeviceCard> cards)
    {
        if (!selected.AllowsBinding) return [];
        var source = new Candidate(selected);
        return cards.Where(c => c.Id != selected.Id && c.AllowsBinding).Select(c => new Candidate(c))
            .OrderBy(c => c.Card.PanelGroup == PanelGroup.Hidden)
            .ThenBy(c => ConflictingKinds(source.Kinds, c.Kinds))
            .ThenBy(c => source.Brand != Vendor.Other && c.Brand != Vendor.Other && source.Brand != c.Brand)
            .ThenBy(c => IdentityConflict(source, c))
            .ThenByDescending(c => SharedIdentity(source, c))
            .ThenByDescending(c => SharesHint(selected, c.Card))
            .ThenByDescending(c => SameCatalogueModel(source, c))
            .ThenByDescending(c => source.Models.Overlaps(c.Models))
            .ThenByDescending(c => source.Kinds.Overlaps(c.Kinds))
            .ThenByDescending(c => source.Brand != Vendor.Other && source.Brand == c.Brand)
            .ThenByDescending(c => source.Title.Length > 0 && source.Title == c.Title)
            .ThenBy(c => c.Links.IsSubsetOf(source.Links))
            .ThenBy(c => c.Card.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.Card.Id, StringComparer.Ordinal)
            .Select(c => new AssociationCandidate(c.Card, Reason(source, c))).ToArray();
    }

    private static AssociationReason Reason(Candidate source, Candidate target)
    {
        if (ConflictingKinds(source.Kinds, target.Kinds)) return AssociationReason.DifferentKind;
        if (source.Brand != Vendor.Other && target.Brand != Vendor.Other && source.Brand != target.Brand)
            return AssociationReason.DifferentBrand;
        if (IdentityConflict(source, target)) return AssociationReason.None;
        if (SharedIdentity(source, target)) return AssociationReason.PhysicalIdentity;
        if (SharesHint(source.Card, target.Card)) return AssociationReason.SystemHint;
        if (SameCatalogueModel(source, target)) return AssociationReason.KnownModel;
        if (source.Models.Overlaps(target.Models)) return AssociationReason.Model;
        return source.Title.Length > 0 && source.Title == target.Title
            ? AssociationReason.SimilarTitle : AssociationReason.None;
    }

    public static BindingConflict? GetConflict(DeviceCard selected, DeviceCard candidate)
    {
        var a = KnownKinds(selected);
        var b = KnownKinds(candidate);
        return ConflictingKinds(a, b) ? new(selected.Id, a, candidate.Id, b) : null;
    }

    public static IReadOnlySet<DeviceKind> KnownKinds(DeviceCard card)
    {
        var kinds = new HashSet<DeviceKind>();
        foreach (var channel in card.Channels) Add(channel.Device.Kind);
        foreach (var connection in card.BoundConnections) Add(connection.Kind);
        return kinds;

        void Add(DeviceKind kind)
        {
            if (kind is not (DeviceKind.Other or DeviceKind.Receiver)) kinds.Add(kind);
        }
    }

    private static bool ConflictingKinds(IReadOnlySet<DeviceKind> a, IReadOnlySet<DeviceKind> b) =>
        a.Count > 0 && b.Count > 0 && (a.Count > 1 || b.Count > 1 || !a.Overlaps(b));

    private static bool SharesHint(DeviceCard selected, DeviceCard candidate) =>
        selected.Channels.Any(a => candidate.Channels.Any(b =>
            a.Device.Link != b.Device.Link && Related(a.Device, b.Device) &&
            !(a.Device.IsBluetooth && b.Device.IsBluetooth && a.Device.RadioHint != null &&
              b.Device.RadioHint != null && a.Device.RadioHint != b.Device.RadioHint)));

    // Build once per card, including the catalogue model of any unplugged mode.
    private sealed class Candidate
    {
        public DeviceCard Card { get; }
        public IReadOnlySet<DeviceKind> Kinds { get; }
        public Vendor Brand { get; }
        public string Title { get; }
        public HashSet<string> Models { get; } = new(StringComparer.Ordinal);
        public HashSet<LinkKind> Links { get; } = [];
        public string? Identity { get; }
        public string? Model { get; private set; }
        public bool FromCatalogue { get; private set; }
        public bool CanSuggest { get; private set; }
        public bool Present { get; }
        public bool Arrived { get; }
        public bool Departed { get; }

        public Candidate(DeviceCard card)
        {
            Card = card;
            Kinds = KnownKinds(card);
            Title = ModelKey(card.Title, false);
            CanSuggest = card.AllowsBinding && !card.Options.Hidden && !card.Paused && Kinds.Count == 1;
            foreach (var channel in card.Channels)
            {
                var device = channel.Device;
                var brand = BrandOf(device);
                if (Brand != Vendor.Other && brand != Vendor.Other && Brand != brand) CanSuggest = false;
                if (Brand == Vendor.Other) Brand = brand;
                if (device.PhysicalIdentity is { } identity)
                {
                    if (!ValidHint(identity) || Identity != null && Identity != identity) CanSuggest = false;
                    else Identity = identity;
                }
                Present |= channel.Discovered && channel.State != LinkState.Offline && channel.Error != Failure.Disconnected;
                if (device.RecentTransition)
                {
                    Arrived |= channel.Discovered && channel.State == LinkState.Online && channel.Error != Failure.Disconnected;
                    Departed |= !channel.Discovered || channel.State == LinkState.Offline || channel.Error == Failure.Disconnected;
                }
                Links.Add(device.Link);
                string name = ModelKey(device.Name, device.IsBluetooth);
                Models.Add(name);
                string? catalogue = device.IsBluetooth && channel.Discovered ? BluetoothModel(device) :
                    !channel.Discovered || device.UsbMatch is UsbMatch.IdentificationOnly or UsbMatch.VerifiedPath or UsbMatch.Preview
                        ? device.Label : null;
                string? known = CatalogueKey(device.Kind, device.Link, catalogue);
                if (channel.AdapterConflict || !Eligible(device, known != null || channel.Discovered && catalogue != null))
                    CanSuggest = false;
                AddModel(known, device.Label is { } label ? ModelKey(label, device.IsBluetooth) : name);
            }
            foreach (var connection in card.BoundConnections)
            {
                Links.Add(connection.Link);
                if (!connection.Discovered && connection.Model != null &&
                    !card.Channels.Any(c => c.Device.Id == connection.Id))
                    AddModel(CatalogueKey(connection.Kind, connection.Link, connection.Model),
                        ModelKey(connection.Model, connection.Link is LinkKind.Bluetooth or LinkKind.BluetoothLE));
            }
            Models.Remove(string.Empty);
        }

        private void AddModel(string? known, string name)
        {
            Models.Add(name);
            if (known == null && !Distinctive(name)) return;
            string key = known ?? name;
            Models.Add(key);
            if (Model != null && Model != key) CanSuggest = false;
            Model = key;
            FromCatalogue |= known != null;
        }
    }

    [GeneratedRegex(@"2\.4G(?:HZ)?|[\p{L}\p{N}+]+")]
    private static partial Regex ModelWords();

    private static string ModelKey(string name, bool bluetooth)
    {
        // Keep the complete model and its modifiers (including '+'). Never match a
        // substring such as M1 in M10, or use a generic transport/type as a model.
        var text = name.Trim().ToUpperInvariant();
        var key = new StringBuilder(text.Length);
        bool trailingSlot = false;
        foreach (var match in ModelWords().EnumerateMatches(text))
        {
            var word = text.AsSpan(match.Index, match.Length);
            if (word is "NUPHY" or "ATK" or "LAMZU" or "HUAWEI" or
                "USB" or "BT" or "BLE" or "BLUETOOTH" or "2.4G" or "2.4GHZ" or "WIRED" or "WIRELESS" or
                "HID" or "COMPLIANT" or "GENERIC" or "INPUT" or "GAMING" or "DEVICE" or "RECEIVER" or "DONGLE" or
                "MOUSE" or "KEYBOARD" or "BLUETOOTHLE" or "LE" or "LOW" or "ENERGY" or "低功耗蓝牙" or
                "HEADSET" or "GAMEPAD" or "CONTROLLER" or "蓝牙" or "有线" or "无线" or "接收器" or "无线接收器" or
                "鼠标" or "无线鼠标" or "蓝牙鼠标" or "键盘" or "无线键盘" or "蓝牙键盘" or
                "耳机" or "蓝牙耳机" or "手柄" or "外设") continue;
            // Bluetooth profile suffix, e.g. Node 75 LP-1. Preserve model numbers like X-1.
            trailingSlot = bluetooth && word is "1" or "2" or "3" && match.Index > 0 &&
                text[match.Index - 1] == '-' && text.AsSpan(0, match.Index).ContainsAnyInRange('0', '9');
            key.Append(word);
        }
        if (trailingSlot) key.Length--;
        return key.Length < 2 ? string.Empty : key.ToString();
    }
}
