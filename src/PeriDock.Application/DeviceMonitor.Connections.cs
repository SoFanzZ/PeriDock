using PeriDock.Core;

namespace PeriDock.Application;

// The only model text retained here is a fixed label supplied by the adapter catalogue.
// Never persist Windows friendly names, serial numbers, raw paths or reusable unit IDs.
public sealed record ConnectionInfo(DeviceKind Kind, Vendor Vendor, string? CableModel)
{
    public string? ReceiverModel { get; init; }
    public string? NearLinkModel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BluetoothModel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PairProof { get; init; }
    private static bool ValidModel(string? value) =>
        value is null || (value.Length is > 0 and <= 80 && !value.Any(char.IsControl));
    internal bool IsValid => Enum.IsDefined(Kind) && Enum.IsDefined(Vendor) &&
        ValidModel(CableModel) && ValidModel(ReceiverModel) && ValidModel(NearLinkModel) && ValidModel(BluetoothModel) &&
        (PairProof == null || PairProof.Length == 64 && PairProof.All(char.IsAsciiHexDigitUpper));

    internal string? Model(LinkKind link) => link switch
    {
        LinkKind.Cable => CableModel,
        LinkKind.Receiver => ReceiverModel,
        LinkKind.NearLink => NearLinkModel,
        LinkKind.Bluetooth or LinkKind.BluetoothLE => BluetoothModel,
        _ => null
    };

    internal string DisplayName(LinkKind link)
    {
        if (Model(link) is { } model) return model;
        var name = Kind switch
        {
            DeviceKind.Mouse => "鼠标",
            DeviceKind.Keyboard => "键盘",
            DeviceKind.Headset => "耳机",
            DeviceKind.Gamepad => "手柄",
            DeviceKind.Receiver => "接收器",
            _ when link == LinkKind.Receiver => "无线接收器",
            _ => "外设"
        };
        return Vendor == Vendor.Other ? name : $"{Vendor.ToString().ToUpperInvariant()} {name}";
    }
}

public sealed partial class DeviceMonitor
{
    // New catalogue entries can change the link suffix of the very same HID bus.
    // Upgrade only a previously user-bound, sample-free USB identity. Never use
    // a matching product name to merge two different buses or overwrite a new profile.
    private bool UpgradeUsbBinding(Endpoint device, ScanResult scan)
    {
        if (device is not { Link: LinkKind.Cable or LinkKind.Receiver, Label: not null, ConfirmedIdentity: null,
                Interfaces.Count: > 0, DiscoveryError: Failure.None } || scan.UsbError != Failure.None) return false;
        var old = new ChannelKey(device.BusId, LinkKind.Usb).Id;
        string current = device.Id;
        if (!preferences.Groups.TryGetValue(old, out var owner)) return false;
        var previous = preferences.KnownConnections.GetValueOrDefault(old);
        if (previous != null &&
            (previous.Kind != DeviceKind.Other && previous.Kind != device.Kind &&
                !(previous.Kind == DeviceKind.Receiver && device.Link == LinkKind.Receiver) ||
             previous.Vendor != Vendor.Other && previous.Vendor != device.Vendor)) return false;
        // Slots and replaceable children may belong to different peripherals. Only
        // upgrade an explicitly bound, previously unmeasured, single-device radio.
        if (device.Link == LinkKind.Receiver &&
            (device is not { ReceiverSlots: 0, Key: { Child: null, Slot: 1 },
                UsbMatch: UsbMatch.Preview or UsbMatch.IdentificationOnly } ||
             preferences.Bindings.ContainsKey(current) || preferences.PreviouslySeparate.Contains(current) ||
             preferences.KnownConnections.ContainsKey(current) ||
             previous == null && !CorroboratedLegacyReceiver(device, old, owner, scan)))
            return false;
        if (preferences.Groups.ContainsKey(current) || preferences.Groups.ContainsValue(current) ||
            preferences.Devices.ContainsKey(current) || preferences.PanelPositions.ContainsKey(current) ||
            preferences.Pinned == current || preferences.Last.ContainsKey(old) || preferences.Last.ContainsKey(current) ||
            preferences.OfflineLevels.ContainsKey(old) || preferences.OfflineLevels.ContainsKey(current) ||
            preferences.Alerts.Keys.Any(k => k.StartsWith(current + "/", StringComparison.Ordinal)) ||
            scan.Endpoints.Count(d => d.BusId == device.BusId) != 1) return false;

        if (routes.Remove(old, out var obsolete))
            Invalidate(obsolete, LinkState.Offline, Failure.Disconnected, rememberPrevious: false);
        MoveConnection(old, current, owner);
        return true;
    }

    // 1.0 saved the explicit USB group, but not its kind or vendor. An
    // identification-only receiver can keep that connection when a recognised
    // peer in the same group corroborates it. This can never enable a query.
    private bool CorroboratedLegacyReceiver(Endpoint receiver, string old, string owner, ScanResult scan)
    {
        if (receiver is not { UsbMatch: UsbMatch.IdentificationOnly, PreviewProtocol: false,
                AutoReadCandidate: false, Vendor: not Vendor.Other, Kind: not (DeviceKind.Other or DeviceKind.Receiver) } ||
            !ReadingChoice.ValidChannel(receiver.Id) || preferences.ReadingChoices.ContainsKey(old) ||
            preferences.ReadingChoices.ContainsKey(receiver.Id) || preferences.PreviouslySeparate.Contains(old)) return false;
        bool confirmed = false;
        foreach (var peer in scan.Endpoints)
        {
            if (peer.Id == old || preferences.Groups.GetValueOrDefault(peer.Id) != owner) continue;
            if (scan.ErrorFor(peer.Link) != Failure.None || peer.DiscoveryError != Failure.None ||
                peer.Kind != receiver.Kind || peer.Vendor != receiver.Vendor ||
                removedWhileScanning?.Any(r => r.Affects(peer)) == true) return false;
            if (peer.IsBluetooth || peer.Link == LinkKind.Cable) confirmed = true;
        }
        return confirmed;
    }

    // A single verified receiver can be asleep during the user's explicit link.
    // Resolve only that unmeasured placeholder on the first successful report.
    // Never infer a match from the model name or migrate a previous mouse.
    private bool ResolveFirstOwner(Endpoint address, string child)
    {
        if (address is not { Link: LinkKind.Receiver, ReceiverSlots: 0, FixedReceiverRoles: false,
            Key: { Slot: 1, Child: null }, UsbMatch: UsbMatch.VerifiedPath, PreviewProtocol: false,
            ConfirmedIdentity: null, DiscoveryError: Failure.None } || UsbError != Failure.None) return false;
        var old = address.Id;
        var owner = preferences.Groups.GetValueOrDefault(old);
        if (owner != null && !preferences.Groups.Any(pair => pair.Key != old && pair.Value == owner) ||
            owner == null && (preferences.Groups.ContainsValue(old) ||
                preferences.Alerts.Keys.Any(k => k.StartsWith(old + "/", StringComparison.Ordinal))) ||
            preferences.Bindings.ContainsKey(old) || preferences.Last.ContainsKey(old) ||
            preferences.PreviouslySeparate.Contains(old) || preferences.ReadingChoices.ContainsKey(old) ||
            preferences.OfflineLevels.ContainsKey(old)) return false;

        bool PriorChild(string key) => key != old && key.StartsWith(address.BusId, StringComparison.Ordinal) &&
            ChannelKey.TryParse(key, out var candidate) &&
            candidate.Child != null && (candidate with { Child = null }) == address.Key;
        // Old backups may still refer to an earlier owner even without a binding entry.
        if (preferences.Groups.Keys.Any(PriorChild) || preferences.Groups.Values.Any(PriorChild) ||
            preferences.KnownConnections.Keys.Any(PriorChild) || preferences.Last.Keys.Any(PriorChild) ||
            preferences.Devices.Keys.Any(PriorChild) || preferences.PanelPositions.Keys.Any(PriorChild) ||
            preferences.OfflineLevels.Keys.Any(PriorChild) || preferences.PreviouslySeparate.Any(PriorChild) ||
            preferences.ReadingChoices.Keys.Any(PriorChild) || preferences.Pinned is { } pin && PriorChild(pin)) return false;
        // Keys use "channel/part". An old alert may be the last trace of a previous owner.
        foreach (var key in preferences.Alerts.Keys)
        {
            int split = key.IndexOf('/');
            if (split > 0 && key.StartsWith(address.BusId, StringComparison.Ordinal) && PriorChild(key[..split])) return false;
        }
        var current = (address.Key with { Child = child }).Id;
        if (owner != null) MoveConnection(old, current, owner);
        else
        {
            // The unpaired address was never a group. Do not create a self
            // binding or move a hardware authorization to the first child.
            preferences.KnownConnections.Remove(old);
            MoveGroupSettings(old, current);
        }
        return true;
    }

    private void MoveConnection(string old, string current, string owner)
    {
        // The same connection may gain a more specific identity while Undo
        // is visible. Translate the saved membership without resetting its timer.
        lastBinding?.ResolveOwner(old, current);
        preferences.Groups.Remove(old);
        preferences.Groups[current] = owner;
        BindingAlerts.Rename(preferences, old, current);
        if (preferences.PreviouslySeparate.Remove(old)) preferences.PreviouslySeparate.Add(current);
        preferences.KnownConnections.Remove(old);
        // The catalogue now selects a different protocol. Carry the need to confirm
        // across a reclassification, never an old permission to issue a query.
        if (preferences.ReadingChoices.Remove(old, out var choice) && ReadingChoice.ValidChannel(current))
            preferences.ReadingChoices.TryAdd(current, new(choice.Fingerprint, false) { Protected = true });
        foreach (var member in preferences.Groups.Where(p => p.Value == old).Select(p => p.Key).ToArray())
            preferences.Groups[member] = current;
        MoveGroupSettings(old, current);
    }

    private void MoveGroupSettings(string from, string to)
    {
        if (preferences.Devices.Remove(from, out var options)) preferences.Devices[to] = options;
        if (preferences.PanelPositions.Remove(from, out var positions)) preferences.PanelPositions[to] = positions;
        if (preferences.Pinned == from) preferences = preferences with { Pinned = to };
        foreach (var key in preferences.Alerts.Keys.Where(k => k.StartsWith(from + "/", StringComparison.Ordinal)).ToArray())
        {
            preferences.Alerts[to + key[from.Length..]] = preferences.Alerts[key];
            preferences.Alerts.Remove(key);
        }
    }

    private bool RememberConnection(Endpoint device)
    {
        if (device.ConfirmedIdentity != null ||
            !Preferences.HasRoom(preferences.KnownConnections, device.Id)) return false;
        var info = new ConnectionInfo(device.Kind, device.Vendor, device.Link == LinkKind.Cable ? device.Label : null)
        {
            ReceiverModel = device.Link == LinkKind.Receiver ? device.Label : null,
            NearLinkModel = device.Link == LinkKind.NearLink ? device.Label : null,
            BluetoothModel = device.IsBluetooth ? DeviceAssociations.BluetoothModel(device) : null,
            PairProof = preferences.KnownConnections.GetValueOrDefault(device.Id)?.PairProof
        };
        if (!info.IsValid || preferences.KnownConnections.GetValueOrDefault(device.Id) == info) return false;
        preferences.KnownConnections[device.Id] = info;
        return true;
    }

    // These rows belong only to binding review. They have no live handle, readings, polling,
    // history collection or notifications. Old settings have keys but no catalogue details.
    public IReadOnlyList<DeviceCard> RememberedConnections()
    {
        lock (sync)
        {
            if (disposed) return [];
            var visible = routes.Values.Select(Group).ToHashSet(StringComparer.Ordinal);
            var missing = new List<ChannelView>();
            foreach (var id in preferences.Last.Keys.Concat(preferences.Devices.Keys)
                .Concat(preferences.KnownConnections.Keys).Concat(preferences.Groups.Keys).Distinct(StringComparer.Ordinal))
            {
                var group = preferences.Groups.GetValueOrDefault(id, id);
                if (visible.Contains(group) || !ChannelKey.TryParse(id, out var key)) continue;
                if (!preferences.GamepadsEnabled && key.Link is LinkKind.GamepadWireless or LinkKind.GamepadWired) continue;
                // A receiver can be re-paired to a new child, even in the same USB port.
                if (key.Slot != null &&
                    preferences.Bindings.GetValueOrDefault((key with { Child = null }).Id) != key.Child) continue;
                // A setting saved on an empty slot is not proof of a child. Known
                // non-slotted receivers (including identification-only models)
                // remain selectable even when their first battery read is pending.
                if (key is { Link: LinkKind.Receiver, Slot: not null, Child: null } &&
                    (key.Slot > 1 || !preferences.KnownConnections.ContainsKey(id) &&
                        preferences.Last.GetValueOrDefault(id) is not { Count: > 0 })) continue;
                if (key.Link == LinkKind.Usb && preferences.For(id).Alias == null &&
                    !preferences.KnownConnections.ContainsKey(id) && !preferences.Groups.ContainsKey(id)) continue;
                var info = preferences.KnownConnections.GetValueOrDefault(id) ??
                    new ConnectionInfo(DeviceKind.Other, Vendor.Other, null);
                var device = new Endpoint(key, info.DisplayName(key.Link), info.Kind, LinkState.Offline, info.Vendor,
                    Label: info.Model(key.Link));
                missing.Add(new(device, LinkState.Offline, Failure.Disconnected, [], [], preferences.For(group).Paused)
                    { Discovered = false });
            }
            return missing.Count == 0 ? [] : DeviceLayout.Cards(missing, preferences);
        }
    }

    public bool DismissAssociation(string current, string peer)
    {
        lock (sync)
        {
            if (disposed) return false;
            var cards = Snapshot().Concat(RememberedConnections()).ToArray();
            if (cards.FirstOrDefault(c => c.Id == current) is not { } owner ||
                DeviceAssociations.Suggest(owner, cards)?.Id != peer) return false;
            if (SuppressPair(current, peer)) Save();
            return true;
        }
    }

    private bool SuppressPair(string first, string second)
    {
        if (first == second) return false;
        string key = DeviceAssociations.SuggestionKey(first, second);
        var list = preferences.DismissedAssociations;
        if (list.Contains(key)) return false;
        if (list.Count >= Preferences.SuggestionLimit) list.RemoveAt(0);
        list.Add(key);
        return true;
    }

    private bool Suppressed(string first, string second) =>
        preferences.DismissedAssociations.Contains(DeviceAssociations.SuggestionKey(first, second));

    private void ResetAfterBinding(Route route) =>
        Invalidate(route, route.Present ? LinkState.Unknown : LinkState.Offline,
            route.Present ? Failure.Unavailable : Failure.Disconnected);

    // A temporary group owns no physical channel. After its last split or merge the
    // separate channels resume their own preferences, and the group has no further use.
    private void RetireGroup(string id, string newOwner)
    {
        if (!IsTemporaryGroup(id)) return;
        preferences.Devices.Remove(id);
        preferences.PanelPositions.Remove(id);
        foreach (string key in preferences.Alerts.Keys.Where(k => k.StartsWith(id + "/", StringComparison.Ordinal)).ToArray())
            preferences.Alerts.Remove(key);
        if (preferences.Pinned == id) preferences = preferences with { Pinned = newOwner };
    }

    // Removing one mode from a multi-mode card must not ungroup the other modes, even
    // when all but one were unplugged before launch. A two-mode card uses Split instead.
    public bool TryDetach(string groupId, string channelId) => TryDetach(groupId, channelId, null);

    public bool TryDetach(DeviceCard shown, string channelId) => TryDetach(shown.Id, channelId, shown);

    private bool TryDetach(string groupId, string channelId, DeviceCard? shown)
    {
        lock (sync)
        {
            if (disposed || preferences.Groups.GetValueOrDefault(channelId) != groupId) return false;
            var card = Snapshot().FirstOrDefault(c => c.Id == groupId);
            if (card == null || shown != null && !ConnectionBinding.StillCurrent(shown, card) ||
                !card.BoundConnections.Any(c => c.Id == channelId && c.CanDetach)) return false;
            var members = preferences.Groups.Where(p => p.Value == groupId && p.Key != channelId)
                .Select(p => p.Key).ToArray();
            if (members.Length < 2) return false;
            lastBinding = null;
            var affected = routes.Values.Where(r => Group(r) == groupId).ToArray();
            if (preferences.PreviouslySeparate.Remove(channelId)) preferences.Groups[channelId] = channelId;
            else preferences.Groups.Remove(channelId);
            string remaining = groupId;
            if (groupId == channelId)
            {
                // Do not overwrite independent settings held for a future split.
                string successor = members.FirstOrDefault(id => !preferences.Devices.ContainsKey(id) &&
                    !preferences.PanelPositions.ContainsKey(id)) ?? "manual-" + Guid.NewGuid().ToString("N");
                foreach (var id in members) preferences.Groups[id] = successor;
                MoveGroupSettings(groupId, successor);
                remaining = successor;
            }
            foreach (var member in members) SuppressPair(channelId, member);
            SuppressPair(channelId, remaining);
            BindingAlerts.Separate(preferences, card, remaining);
            PruneInactiveAlerts(keep: [remaining, channelId]);
            foreach (var route in affected) ResetAfterBinding(route);
            Save();
        }
        PublishChange();
        return true;
    }

    public bool TryMerge(string primary, string secondary, DeviceSettings? keep = null, BindingConflict? confirmation = null,
        bool requireSuggestion = false) => TryMerge(primary, secondary, keep, confirmation, requireSuggestion, null);

    public bool TryMerge(ConnectionBinding request) => TryMerge(request.Primary, request.Secondary,
        request.Keep, request.Confirmation, request.RequireSuggestion, request);

    private bool TryMerge(string primary, string secondary, DeviceSettings? keep, BindingConflict? confirmation,
        bool requireSuggestion, ConnectionBinding? request)
    {
        lock (sync)
        {
            if (disposed || primary == secondary || keep is { IsValid: false }) return false;
            var cards = Snapshot();
            var first = cards.FirstOrDefault(c => c.Id == primary);
            var second = cards.FirstOrDefault(c => c.Id == secondary);
            if (first == null && second == null) return false;
            if (requireSuggestion || first == null || second == null)
            {
                var remembered = RememberedConnections();
                first ??= remembered.FirstOrDefault(c => c.Id == primary);
                second ??= remembered.FirstOrDefault(c => c.Id == secondary);
                if (requireSuggestion && (first == null || second == null || Suppressed(primary, secondary) ||
                    DeviceAssociations.Suggest(first, cards.Concat(remembered))?.Id != secondary)) return false;
            }
            if (first == null || second == null || !first.AllowsBinding || !second.AllowsBinding)
                return false;
            if (request != null && (!ConnectionBinding.StillCurrent(request.PrimaryCard, first) ||
                !ConnectionBinding.StillCurrent(request.SecondaryCard, second))) return false;
            // Recheck the live snapshot under the lock. Discovery may have identified a generic USB
            // device after it appeared in the picker, or restored a previously missing group member.
            if (DeviceAssociations.GetConflict(first, second) is { } conflict && !conflict.Matches(confirmation)) return false;

            keep ??= first.Options;
            var channels = first.Channels.Concat(second.Channels).ToArray();
            var added = channels.Count(c => !preferences.Groups.ContainsKey(c.Device.Id));
            HashSet<string> superseded = new(StringComparer.Ordinal);
            foreach (var c in channels)
            {
                var key = c.Device.Key;
                if (key is not { Slot: not null, Child: not null }) continue;
                string address = (key with { Child = null }).Id;
                if (preferences.Bindings.GetValueOrDefault(address) != key.Child) return false;
                // Upgrade an old, empty slot only when the user explicitly binds
                // its verified child to that very group. Never replace a real owner.
                if (preferences.Groups.TryGetValue(address, out var owner) &&
                    (owner == primary || owner == secondary) && !preferences.PreviouslySeparate.Contains(address) &&
                    !channels.Any(x => x.Device.Id == address)) superseded.Add(address);
            }
            if (preferences.Groups.Count + added - superseded.Count > Preferences.DeviceLimit ||
                (keep != first.Options && !Preferences.HasRoom(preferences.Devices, primary))) return false;
            lastBinding = new(preferences, first, second, keep, time, superseded);
            if (keep != first.Options) preferences.Devices[primary] = keep;
            // A manually chosen USB mode can have no adapter or accepted sample.
            // Remember only its category. A picker placeholder must never replace a known label.
            foreach (var route in routes.Values.Where(r => Group(r) == primary || Group(r) == secondary))
                RememberConnection(DisplayEndpoint(route));
            DeviceLayout.Merge(preferences, first, second);
            ClearPairProofs(primary);
            BindingAlerts.Join(preferences, first, secondary: false);
            BindingAlerts.Join(preferences, second, secondary: true);
            foreach (var address in superseded)
            {
                BindingAlerts.Rename(preferences, address, channels.First(c =>
                    (c.Device.Key with { Child = null }).Id == address).Device.Id);
                preferences.Groups.Remove(address);
            }
            RetireGroup(secondary, primary);
            lastBinding.CombineAlerts(preferences);
            if (preferences.Pinned == secondary) preferences = preferences with { Pinned = primary };
            foreach (var route in routes.Values.Where(r => Group(r) == primary))
                ResetAfterBinding(route);
            Save();
        }
        PublishChange();
        return true;
    }

    // An explicit merge or split replaces the earlier automatic decision.
    private void ClearPairProofs(string owner)
    {
        foreach (var (id, group) in preferences.Groups)
            if (group == owner && preferences.KnownConnections.GetValueOrDefault(id) is { PairProof: not null } info)
                preferences.KnownConnections[id] = info with { PairProof = null };
    }
}
