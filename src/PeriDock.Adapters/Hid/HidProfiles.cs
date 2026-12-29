using System.Collections.Frozen;
using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Null means a field that is not constrained by the protocol. A report length of zero
// explicitly means that this collection must not provide that direction of transfer.
internal readonly record struct HidShape(ushort Page, ushort Usage, int? Input, int? Output, int? Feature,
    int? Interface = null, int? SiblingBytes = null, byte? DedicatedReport = null, int? AlternateInterface = null,
    int? SiblingFeature = null)
{
    internal HidInterface? Select(IReadOnlyList<HidInterface> all, out bool ambiguous, bool descriptorOnly = false)
    {
        ambiguous = false;
        HidInterface? found = null;
        HidInterface? otherFeature = null;
        for (int i = 0; i < all.Count; i++)
        {
            var port = all[i];
            if (port.Page != Page || port.Usage != Usage) continue;
            // Multiple standard keyboard descriptors are common. Only for a metadata-only
            // companion may we disregard siblings with a different, known layout.
            if (descriptorOnly && (!LengthsMatch(port) || Interface != null && port.Interface != Interface)) continue;
            if (DedicatedReport == 0x4d && MchoseInfo.IsCableSibling(port)) continue;
            // A sibling is excluded only by affirmative evidence of a different dedicated ID.
            // An unreadable descriptor or two collections with the same ID still block selection.
            if (DedicatedReport.HasValue && port.DedicatedReport.HasValue && port.DedicatedReport != DedicatedReport)
                continue;
            if (SiblingBytes is int sibling && port.InputLength == sibling &&
                port.OutputLength == sibling && port.FeatureLength == 0) continue;
            // Some products expose another vendor feature at the same usage
            // on the same interface. Exclude only the known, different size.
            if (SiblingFeature == port.FeatureLength && port.Interface == Interface &&
                port.InputLength == 0 && port.OutputLength == 0)
            {
                if (otherFeature != null) { ambiguous = true; return null; }
                otherFeature = port;
                continue;
            }
            if (found != null) { ambiguous = true; return null; }
            found = port;
        }
        if (found != null && found.HandleKey == otherFeature?.HandleKey) { ambiguous = true; return null; }
        return found != null && (Interface == null || found.Interface == Interface ||
            AlternateInterface != null && found.Interface == AlternateInterface) &&
            (DedicatedReport == null || found.DedicatedReport == DedicatedReport) && LengthsMatch(found)
            ? found : null;
    }

    private bool LengthsMatch(HidInterface port) =>
        (Input == null || port.InputLength == Input) &&
        (Output == null || port.OutputLength == Output) &&
        (Feature == null || port.FeatureLength == Feature);
}

// This catalogue contains identities and layouts, never arbitrary packets or code from external files.
// Only the original, hardware-tested signatures bypass the preview gate.
internal sealed record HidProfile(ushort Vid, ushort Pid, ushort? Revision, ImmutableArray<string> Products,
    string Model, DeviceKind Kind, LinkKind Link, HidProtocol Protocol, HidShape Channel,
    string Source, HidShape? Companion = null, Vendor Vendor = Vendor.Other,
    Capability Capabilities = Capability.Percent | Capability.Charging, bool Preview = true, ushort? StatusProduct = null,
    int Slots = 0, StatusReportPair? Reports = null, HidShape? SecondRole = null)
{
    // New profiles stay manual, including new users of an existing decoder.
    internal bool ReviewedForAutomatic { get; init; }
    internal bool FamilyMatch { get; init; }
    internal bool InputQuery { get; init; }
    internal bool PollSensitive => RadioHeadsets.Supports(Protocol) || Protocol == HidProtocol.RazerAudio && Link != LinkKind.Cable ||
        Protocol is HidProtocol.ByShared or HidProtocol.RogAudio or HidProtocol.RogReceiver or
        HidProtocol.Flydigi or HidProtocol.HecateG5M or HidProtocol.Centurion or HidProtocol.CenturionF2 or
        HidProtocol.GameSirInfo or HidProtocol.GameSirNova ||
        this is { Link: LinkKind.Receiver, Kind: DeviceKind.Keyboard, InputQuery: false,
        Protocol: HidProtocol.MchoseInfo or HidProtocol.VgnBoard or HidProtocol.CounterBoard or HidProtocol.RogDirect
            or HidProtocol.SonixLevel or HidProtocol.SonixPage or HidProtocol.Retro87 or HidProtocol.Slipstream };

    // Both discovery and the offline catalogue use this policy. A candidate
    // still needs the monitor's permission and the transport's handle checks.
    internal bool AutoReadCandidate => ReviewedForAutomatic && Preview && SecondRole == null &&
        Protocol switch
        {
            _ when InputQuery => InputStatus.Reviewed(this),
            HidProtocol.RazerFeature => !PollSensitive && Slots == 0 && RazerStatus.ReviewedLayout(this),
            HidProtocol.HidPlus => !PollSensitive && (HidPlus.ReviewedCable(this) || HidPlus.ReviewedReceiver(this)),
            HidProtocol.NinjaPower => !PollSensitive && Slots == 0 && NinjaForce.ReviewedPower(this),
            HidProtocol.NuPhy => !PollSensitive && Slots == 0 && NuPhyWh80.ReviewedCable(this),
            HidProtocol.DriverCore => DriverCore.Reviewed(this),
            _ when FamilyMatch => SharedBattery.Reviewed(this),
            _ => Slots == 0 && Channel.Page >= 0xff00 && ReviewedStandardPath
        };

    private bool ReviewedStandardPath => AutomaticHidPolicy.Trigger(this) switch
        {
            AutomaticReadTrigger.Push => true,
            AutomaticReadTrigger.Activity => !PollSensitive,
            AutomaticReadTrigger.Poll => !PollSensitive &&
                (HidCatalog.IsListenOnly(Protocol) || IsReviewedCable || IsReviewedReceiver),
            _ => false
        };

    // Length alone never grants automatic access. Only catalogued vendor I/O
    // pairs may share a collection with unrelated numbered reports.
    internal bool IsAutomaticMatch(HidInterface channel, IReadOnlyList<HidInterface> all)
    {
        if (Protocol == HidProtocol.RazerFeature)
            return AutoReadCandidate && RazerStatus.AutomaticChannel(channel, all);
        // HID++ always validates both short and long collections in AllowsSource.
        if (Protocol == HidProtocol.HidPlus) return AutoReadCandidate;
        if (Protocol == HidProtocol.NinjaPower && InputQuery)
            return AutoReadCandidate && channel is { DedicatedReport: null, DirectionalReports: null,
                SharedReports: null } && Channel.Select(all, out _) == channel;
        if (Protocol == HidProtocol.NinjaPower)
            return AutoReadCandidate && NinjaForce.AutomaticPowerChannel(channel, all);
        if (!AutoReadCandidate || !HidCatalog.IsListenOnly(Protocol) &&
            AutomaticHidPolicy.Trigger(this) != AutomaticReadTrigger.Push &&
            Protocol is not (HidProtocol.NinjaStatus or HidProtocol.Aurora or HidProtocol.DriverCore) &&
            !SharedBattery.FeatureOnly(Protocol) && !HasStatusChannel(channel) ||
            Protocol == HidProtocol.RapooLegacy && channel.DedicatedReport is not (null or 0xbb))
            return false;
        if (Protocol == HidProtocol.MchoseInfo) return MchoseInfo.IsolatedCable(channel, all);
        if (Link == LinkKind.Cable && Protocol is HidProtocol.VgnBoard or HidProtocol.CounterBoard or HidProtocol.ByV4)
            return BoardStatus.IsolatedCable(channel, all);
        if (Protocol == HidProtocol.Keychron8K && Link == LinkKind.Cable)
            return Keychron.IsolatedCable(channel, all);
        if (Protocol == HidProtocol.VgnKc2) return HidCatalog.IsolatedKc2Cable(all);
        if (Protocol == HidProtocol.Evision && channel is not { Interface: >= 0, FeatureLength: 0 }) return false;
        bool sibling = false;
        for (int i = 0; i < all.Count; i++)
        {
            var other = all[i];
            if (ReferenceEquals(other, channel) || other.Page != channel.Page || other.Usage != channel.Usage) continue;
            if (sibling || !IndependentSibling(channel, other)) return false;
            sibling = true;
        }
        return true;
    }

    private bool HasStatusChannel(HidInterface channel)
    {
        if (channel.SharedReports != null) return SharedBattery.SharedPair(this, channel);
        var reports = SharedBattery.LivePair(this, channel);
        if (reports is { } pair && pair.Output != pair.Input)
            return channel.DedicatedReport == null && channel.DirectionalReports == new HidReportIds(pair.Output, pair.Input);
        return channel.DirectionalReports == null && channel.DedicatedReport is byte id &&
            id == (Channel.DedicatedReport ?? reports?.Input);
    }

    private bool IndependentSibling(HidInterface channel, HidInterface other)
    {
        if (Channel.SiblingBytes is not int length || other.HandleKey == channel.HandleKey ||
            other.Interface != channel.Interface || other.InputLength != length || other.OutputLength != length ||
            other.FeatureLength != 0 || other.DedicatedReport is not > 0 ||
            other.DedicatedReport == channel.DedicatedReport) return false;
        return (Protocol, Vid, Pid, length, channel.DedicatedReport) is
            (HidProtocol.CompX, 0x373b, 0x10c7, 20, 8) or
            (HidProtocol.RapooLegacy, 0x24ae, 0x1601, 12, 0xbb) or
            (HidProtocol.RapooLegacy, 0x24ae, 0x1200 or 0x1205 or 0x1211 or 0x1215 or
                0x1233 or 0x1235 or 0x1244 or 0x4415 or 0x4433, 10, 0xbb);
    }

    // Only single-request cable layouts. A positive match on an unnumbered
    // collection (ID 00) is distinct from incomplete report metadata (null).
    private bool IsReviewedCable => Link == LinkKind.Cable &&
        (Products.Length == 1 || Protocol is HidProtocol.NinjaStatus or HidProtocol.VgnBoard or HidProtocol.Evision) &&
        BatteryProtocols.Find(Protocol)?.ReviewedCable?.Invoke(this) == true;

    // A reviewed cable does not grant its receiver permission. Multi-device
    // receivers and unknown firmware families never inherit a mouse rule.
    private bool IsReviewedReceiver => Link == LinkKind.Receiver && Kind == DeviceKind.Mouse && Protocol switch
    {
        HidProtocol.RogDirect => RogDirect.IsReviewedLayout(this),
        HidProtocol.NinjaStatus => NinjaForce.ReviewedReceiver(this),
        _ => false
    };

    internal bool HasName(string value)
    {
        foreach (var product in Products)
            if (string.Equals(product, value, StringComparison.OrdinalIgnoreCase)) return true;
        return Type33Name(value) != null || InputStatus.Alias(this, value);
    }

    private string? Type33Name(string value)
    {
        if (Protocol != HidProtocol.DriverCore || Vendor != Vendor.LunaFury || Pid is not (0x0054 or 0x0084) ||
            value.Length > 96) return null;
        // USB product strings may include a manufacturer, whitespace and a radio suffix.
        // Never use substring/fuzzy matching: an upgrader or another SKU is not an alias.
        string name = value.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        if (name.StartsWith("LUNAFURY", StringComparison.Ordinal)) name = name[8..];
        if (Link == LinkKind.Receiver)
        {
            if (name.EndsWith("DONGLE", StringComparison.Ordinal)) name = name[..^6];
            else if (name.EndsWith("RECEIVER", StringComparison.Ordinal)) name = name[..^8];
            if (name.EndsWith("8K", StringComparison.Ordinal)) name = name[..^2];
        }
        return Products.Contains(name) ? name : null;
    }

    // A single interface rule covers several retail SKUs. Keep the exact
    // catalogue suffix visible, including in offline binding suggestions.
    internal string DisplayModel(string product) =>
        Protocol == HidProtocol.DriverCore && Vendor == Vendor.LunaFury && Pid is 0x0054 or 0x0084
            ? "LunaFury " + Type33Name(product)
            : Model;
}

public static partial class HidCatalog
{
    internal static IReadOnlyList<HidProfile> Profiles { get; } = Array.AsReadOnly<HidProfile>(
    [
        new(0x373B, 0x1303, 0x0120, ["Wireless mouse 8k dongle-M"], "无线鼠标 · ATK 接收器 M",
            DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.CompX, new(0xff02, 2, 17, 17, 0, 1),
            "atk-arc", new(0xff04, 2, null, null, 8, 1), Vendor.Atk, Preview: false),
        new(0x373B, 0x12F7, 0x0200, ["ATK ARC 01  ULTIMATE+", "ATK ARC 01 ULTIMATE+"], "ATK ARC 01 ULTIMATE+",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.CompX, new(0xff02, 2, 17, 17, 0, 1),
            "atk-arc", new(0xff04, 2, 0, 0, 8, 1), Vendor.Atk, Preview: false),
        Maya(0x001e, LinkKind.Receiver), Maya(0x001c, LinkKind.Cable),
        .. DriverCore.Profiles,
        .. SharedBattery.Profiles,
        .. RadioHeadsets.Profiles(),
        new(0x19f5, 0xa011, 0x0116, ["NUPHY WH80", "WH80"], "NuPhy WH80", DeviceKind.Keyboard,
            LinkKind.Cable, HidProtocol.NuPhy, new(1, 0, 65, 65, null, 1), "wh80", Vendor: Vendor.NuPhy,
            Reports: new(0, 0)) { ReviewedForAutomatic = true },
        X1(0x108b, 0xffb2, LinkKind.Cable), X1(0x108c, 0xffb3, LinkKind.NearLink),
        .. InputStatus.Prepare(MouseProfiles()),
        .. InputStatus.Prepare(NinjaForce.Profiles()),
        .. Rapoo.Profiles(),
        .. InputStatus.Prepare(KeyboardProfiles()),
        .. LogitechProfiles(),
        .. InputStatus.Prepare(BoardStatus.Profiles()),
        .. HeadsetStatus.Profiles(),
        .. Slipstream.Profiles(),
        .. PassiveStatus.Profiles(),
        .. RazerStatus.Profiles(),
        .. HyperX.Profiles(),
        .. ByV4.Profiles(),
        .. SteelSeries.Profiles(),
        .. Keychron.Profiles(),
        .. MchoseInfo.Profiles(),
        .. RazerAudio.Profiles(),
        .. RogAudio.Profiles(),
        .. RogReceiver.Profiles(),
        .. RogDirect.Profiles(),
        .. Flydigi.Profiles(),
        .. Retro87.Profiles(),
        .. GameSir.Profiles(),
    ]);

    private static HidProfile Maya(ushort pid, LinkKind link) => new(0x373e, pid, null,
        link == LinkKind.Cable ? ["LAMZU MAYA X"] : ["LAMZU MAYA X", "LAMZU MAYA X 8K DONGLE"],
        "LAMZU Maya X", DeviceKind.Mouse, link, HidProtocol.Aurora,
        link == LinkKind.Cable ? new(0xffff, 0, 0, 0, 65, 2) : new(0xffff, 0, null, null, 65, 2),
        "aurora", Vendor: Vendor.Lamzu) { ReviewedForAutomatic = link == LinkKind.Cable };

    private static HidProfile X1(ushort pid, ushort page, LinkKind link) => new(0x373b, pid, null,
        ["ATK X1 ULTIMATE", "X1 ULTIMATE", "ATK X1", "X1"], "ATK X1 Ultimate", DeviceKind.Mouse,
        link, HidProtocol.Evision, new(page, 1, 64, 64, null), "x1", Vendor: Vendor.Atk,
        Reports: link == LinkKind.Cable ? new(4, 4) : null) { ReviewedForAutomatic = link == LinkKind.Cable };

    private static readonly FrozenDictionary<(ushort Vid, ushort Pid), HidProfile[]> ByProduct =
        Profiles.GroupBy(p => (p.Vid, p.Pid)).ToFrozenDictionary(g => g.Key, g => g.ToArray());

    internal static bool IsPublished(HidProfile p) =>
        ByProduct.TryGetValue((p.Vid, p.Pid), out var rows) && Array.IndexOf(rows, p) >= 0;

    // This negative check can withhold a property, never grant access or assign a
    // child/model. A VID/PID shared with a direct device cannot decide the link.
    internal static bool RadioOnly(ushort vid, ushort pid) => RadioTransport(vid, pid) != null;

    internal static LinkKind? RadioTransport(ushort vid, ushort pid)
    {
        if (vid == 0x19f5 && pid is 0x2620 or 0x3247) return LinkKind.Receiver;
        if (!ByProduct.TryGetValue((vid, pid), out var profiles)) return null;
        var link = profiles[0].Link;
        if (link is not (LinkKind.Receiver or LinkKind.NearLink)) return null;
        for (int i = 1; i < profiles.Length; i++)
        {
            if (profiles[i].Link is not (LinkKind.Receiver or LinkKind.NearLink)) return null;
            // A partial composite with two possible radio families is still a
            // receiver, never a directly attached battery (AJAZZ ED00).
            if (profiles[i].Link != link) link = LinkKind.Receiver;
        }
        return link;
    }

    internal static bool NeedsReportMetadata(ushort vid, ushort pid)
    {
        if (!ByProduct.TryGetValue((vid, pid), out var profiles))
            return HidPlus.CouldBeCable(vid, pid) || SharedBattery.CouldMatch(vid, pid);
        foreach (var profile in profiles)
            if (profile.Protocol == HidProtocol.RapooLegacy || profile.Channel.DedicatedReport.HasValue ||
                profile.Protocol == HidProtocol.HidPlus && profile.AutoReadCandidate ||
                profile.Companion?.DedicatedReport != null ||
                profile.SecondRole?.DedicatedReport != null || profile.AutoReadCandidate && profile.Reports.HasValue)
                return true;
        return false;
    }

    public static HidTarget? Match(Endpoint device) => Match(device, out _);

    // Capability selection and discovery need only a validated layout. Keep it
    // local to this lookup; never reuse an earlier match to authorize a transfer.
    private readonly record struct Layout(HidProfile Profile, HidInterface Channel, HidInterface? Companion);
    internal static HidProfile? ProfileFor(Endpoint device) => MatchCore(device, null, out _)?.Profile;

    private static bool EligibleLayout(Layout match, Endpoint device) =>
        match.Profile.IsAutomaticMatch(match.Channel, device.Interfaces!) &&
        AutomaticHidPolicy.AllowsSource(match.Profile, device);

    internal static HidTarget? Match(Endpoint device, out UsbMatch result)
    {
        if (MatchCore(device, null, out result) is not { } match) return null;
        var profile = match.Profile;
        bool eligible = EligibleLayout(match, device);
        return new(profile.Protocol, match.Channel, profile.DisplayModel(device.Name), profile.Vendor, profile.Kind, profile.Link)
        {
            RequiresPreview = profile.Preview,
            FamilyMatch = profile.FamilyMatch,
            InputQuery = profile.InputQuery,
            AutomaticRead = device.AutomaticRead,
            AutoReadCandidate = eligible,
            RespondingToInput = eligible && device.RespondingToInput && device.AutoReadCandidate &&
                device.AutomaticTrigger == AutomaticReadTrigger.Activity &&
                AutomaticHidPolicy.Trigger(profile) == AutomaticReadTrigger.Activity,
            PushOnly = eligible && device.ListenOnly && device.AutoReadCandidate &&
                device.AutomaticTrigger == AutomaticReadTrigger.Push &&
                AutomaticHidPolicy.Trigger(profile) == AutomaticReadTrigger.Push,
            PollSensitive = profile.PollSensitive || !eligible && profile.InputQuery && profile.Kind == DeviceKind.Keyboard,
            Capabilities = profile.Capabilities,
            StatusProduct = profile.StatusProduct,
            Reports = SharedBattery.LivePair(profile, match.Channel),
            Slots = profile.Slots,
            Companion = match.Companion
        };
    }

    // The offline reviewer uses the production matcher on one proposed revision.
    // Return a verdict only. Never expose an executable target or change the catalog.
    internal static UsbMatch ReviewProfile(Endpoint device, HidProfile proposal)
    {
        _ = MatchCore(device, [proposal], out var result);
        return result;
    }

    private static bool ContainsGamepad(IReadOnlyList<HidInterface> all)
    {
        for (int i = 0; i < all.Count; i++)
            if (FunctionOf(all[i]) == DeviceKind.Gamepad) return true;
        return false;
    }

    private static Layout? MatchCore(Endpoint device, HidProfile[]? subset, out UsbMatch result)
    {
        result = UsbMatch.Unknown;
        if (device.IsBluetooth || device.IsSystemGamepad || device.Interfaces is not { Count: > 0 } all)
            return null;
        // A layout alone cannot resolve conflicting input identities found by
        // discovery. This also applies to verified paths that bypass preview.
        if (device.ConflictingUsbIdentity)
        {
            result = UsbMatch.Ambiguous;
            return null;
        }
        var first = all[0];
        if (BatteryProtocols.RefusedRevision(first.Vid, first.Pid, first.Revision)) return null;
        if (subset == null)
        {
            if (!ByProduct.TryGetValue((first.Vid, first.Pid), out subset))
            {
                var fallback = HidPlus.CableFallback(device) ?? SharedBattery.Fallback(device);
                if (fallback == null) return null;
                subset = [fallback];
            }
        }
        else if (subset.Length != 1 || subset[0].Vid != first.Vid || subset[0].Pid != first.Pid)
        {
            // Only the offline reviewer supplies a candidate outside the product index.
            result = UsbMatch.LayoutMismatch;
            return null;
        }
        result = UsbMatch.LayoutMismatch;
        for (int i = 1; i < all.Count; i++)
        {
            var port = all[i];
            if (port.Vid != first.Vid || port.Pid != first.Pid || port.Revision != first.Revision) return null;
        }
        Layout? target = null;
        foreach (var profile in subset)
        {
            if (profile.FamilyMatch && device is { FamilyMatch: true, UsbMatch: UsbMatch.LayoutMismatch }) continue;
            if (profile.Revision is ushort revision && revision != first.Revision) continue;
            if (RadioHeadsets.Supports(profile.Protocol))
            {
                if (!SharedBattery.AllowsSource(profile, device)) continue;
            }
            else if (!profile.HasName(device.Name) && (!profile.FamilyMatch || !SharedBattery.AcceptName(profile, device)))
                continue;
            bool ambiguous;
            var channel = profile.Protocol switch
            {
                HidProtocol.QuantumUsb or HidProtocol.QuantumRadio => QuantumStatus.Select(all, out ambiguous),
                HidProtocol.KoneAir or HidProtocol.MasterStatus => SharedBattery.SingleMouseChannel(profile, all, out ambiguous),
                _ => profile.Channel.Select(all, out ambiguous)
            };
            if (channel == null && !ambiguous && profile.FamilyMatch)
                channel = SharedBattery.Variant(profile, all);
            if (channel == null && !ambiguous && profile.Protocol == HidProtocol.RapooVt)
                channel = Rapoo.ShortChannel(profile, all);
            if (ambiguous && profile.Protocol == HidProtocol.RazerFeature &&
                profile.Channel.Select(all, out _, descriptorOnly: true) is { } primary &&
                (primary.Page == 1 ? RazerStatus.HasAuxiliaryPointer(primary, all) :
                    RazerStatus.HasAuxiliaryConsumer(primary, all)))
            {
                ambiguous = false;
                channel = primary;
            }
            if (ambiguous) { result = UsbMatch.Ambiguous; return null; }
            if (channel == null) continue;
            if (profile.FamilyMatch && (channel.Interface is < 0 or > 255 ||
                !profile.HasName(device.Name) && !SharedBattery.AllowsSource(profile, device))) continue;
            HidInterface? companion = null;
            if (profile.Companion is { } shape)
            {
                if (profile.Protocol == HidProtocol.Retro87 && ContainsGamepad(all)) continue;
                companion = shape.Select(all, out ambiguous, descriptorOnly: profile.Protocol == HidProtocol.Retro87);
                if (ambiguous) { result = UsbMatch.Ambiguous; return null; }
                if (companion == null || companion.HandleKey == channel.HandleKey) continue;
            }
            if (profile.SecondRole is { } alternate)
            {
                if (device.Key.Child != null || device.Key.Slot is not (null or 1 or 2)) continue;
                var second = alternate.Select(all, out ambiguous);
                if (ambiguous) { result = UsbMatch.Ambiguous; return null; }
                if (second == null || companion == null || second.HandleKey == channel.HandleKey ||
                    second.HandleKey == companion.HandleKey) continue;
                if (device.Key.Slot == 2) companion = second;
            }
            if (target != null) { result = UsbMatch.Ambiguous; return null; }
            target = new(profile, channel, companion);
        }
        if (target is { } match) result = match.Profile.Preview ? UsbMatch.Preview : UsbMatch.VerifiedPath;
        return target;
    }
}
