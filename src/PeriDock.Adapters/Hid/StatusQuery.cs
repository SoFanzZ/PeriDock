using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// The platform accepts only named, catalogued status queries; there is no "send arbitrary bytes" API.
public enum StatusQuery { ReceiverLink, Battery, Charging }
public enum HidExchange { Output, Feature, SetOutput, Listen }
public enum HidProtocol
{
    CompX, Aurora, NuPhy, Evision, CompXControl, SonixLevel, SonixInfo, SonixPage,
    ByShared, ByKeyboard, ByControl, RapooVt, HidPlus,
    CounterBoard, VgnBoard, CherryBoard, CherryBoard2, Aula8K, AtkN9, NovaStation,
    RapooLegacy, Incott, AulaG9, RazerFeature, Haste2, Pulsefire, CloudIII, CloudAlpha, ByV4,
    Aerox, Aerox2, Nova5, Nova7, NovaHub, GameBuds, Arctis7Plus, MHub, MchoseV9, MchoseMc, BragiAudio,
    HidPlusAudio, Centurion, Keychron8K, SonixWide, MchoseGlw, MchoseInfo, SemicoKeyboard, Hecate, RazerAudio,
    RogAudio, VgnKc2, RogReceiver, RogDirect, CompXSingle, CloudFlight2, CloudClassic, InphicKp, HecateG5M, Flydigi,
    Retro87, GameSirInfo, GameSirNova, CenturionF2, Slipstream, NinjaStatus, NinjaPower
}
internal readonly record struct StatusReportPair(byte Output, byte Input);

// HIDP_CAPS.FeatureReportByteLength describes the longest feature, including
// its report ID. A shorter status transfer requires proof of both sizes.
internal readonly record struct FeatureReportLayout(byte Id, int Length, byte OtherId = 0, int OtherLength = 0)
{
    internal bool Fits(int maximum) => Id != 0 && Length >= 2 &&
        (OtherId == 0 ? OtherLength == 0 && maximum == Length :
            OtherId != Id && OtherLength > Length && maximum == OtherLength);
}

public sealed record HidTarget(HidProtocol Protocol, HidInterface Collection, string Model,
    Vendor Vendor, DeviceKind Kind, LinkKind Link)
{
    public bool RequiresPreview { get; init; } = true;
    internal bool AutoReadCandidate { get; init; }
    internal bool PollSensitive { get; init; }
    public Capability Capabilities { get; init; }
    public HidInterface? Companion { get; init; }
    internal HidInterface PortFor(StatusQuery query) => Protocol == HidProtocol.RogReceiver &&
        query == StatusQuery.Battery ? Companion ?? throw new DeviceException(Failure.Unsupported) : Collection;
    internal ushort? StatusProduct { get; init; }
    internal StatusReportPair? Reports { get; init; }
    internal int Slots { get; init; }
}
public sealed record StatusRequest(HidExchange Exchange, byte[] Payload, int ReplyLength,
    Func<ReadOnlyMemory<byte>, bool> IsReply)
{
    // A second operation can only be selected by a compiled protocol after validating this
    // exchange's reply. No session or device-supplied buffer becomes an outgoing request.
    internal Func<ReadOnlyMemory<byte>, StatusRequest>? FollowUp { get; init; }
    internal byte? ExpectedReport { get; init; }
    internal FeatureReportLayout? FeatureLayout { get; init; }
    // Allow a receiver's initial offline response to settle within the
    // existing GET budget. Never resend a status command to wake a device.
    internal Func<ReadOnlyMemory<byte>, bool>? ProvisionalReply { get; init; }
    // Only bridge discovery or verifying a paired model adds a third exchange, under the
    // same deadline, ownership and watch. Later frames cannot raise it.
    internal int ExchangeLimit { get; init; } = 2;
}

public interface IStatusTransport
{
    IDisposable? Claim(Endpoint endpoint) => null;
    Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token);
}

public static partial class HidCatalog
{
    internal static bool IsListenOnly(HidProtocol protocol) =>
        BatteryProtocols.MethodOf(protocol) == BatteryMethod.PassiveReport;

    public static bool NamedReceiver(string name) =>
        name.Contains("dongle", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("receiver", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("transceiver", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("接收器", StringComparison.Ordinal) ||
        name.Contains("收发器", StringComparison.Ordinal) ||
        // "Wireless Mouse" alone also appears on wired devices. Require an
        // adapter label and a radio indicator before rejecting the cable path.
        (name.Contains("adapter", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("adaptor", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("适配器", StringComparison.Ordinal)) &&
        (name.Contains("2.4G", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("2.4 G", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("wireless", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("bluetooth", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("无线", StringComparison.Ordinal) ||
         name.Contains("蓝牙", StringComparison.Ordinal));

    // Identity-only matches can use incomplete enumeration for binding. A
    // reference to the tested U1 layout requires the entire descriptor set.
    public static bool MatchesNode75Sample(Endpoint device) => Node75Check.Select(device) != null;

    private static bool Node75Cable(Endpoint device) =>
        device.Name.Equals("Node 75 LP", StringComparison.OrdinalIgnoreCase) &&
        device.Interfaces is { Count: > 0 } node &&
        node.All(i => i is { Vid: 0x19F5, Pid: 0x1030, Revision: 0x0028 }) &&
        node.Any(i => i is { Interface: 0, Page: 1, Usage: 6, InputLength: 9, OutputLength: 2, FeatureLength: 0 }) &&
        node.Count(i => i is { Page: 1, Usage: 0 }) == 1 &&
        node.Any(i => i is { Interface: 3, Page: 1, Usage: 0, InputLength: 65, OutputLength: 65, FeatureLength: 0 });

    // Sample attribution is display-only. A shared product id or a friendly
    // name cannot identify a revision for which a status operation was refused.
    internal static string? ReferenceModel(Endpoint device)
    {
        if (device.ConflictingUsbIdentity || device.DiscoveryError != Failure.None) return null;
        if (device.UsbMatch == UsbMatch.IdentificationOnly)
        {
            if (device.Vendor != Vendor.NuPhy || device.Kind != DeviceKind.Keyboard ||
                device.Label != NuPhyReceiver.Node75Model) return null;
            if (device.Link == LinkKind.Receiver) return MatchesNode75Sample(device) ? device.Label : null;
            return device.Link == LinkKind.Cable && Node75Cable(device) ? device.Label : null;
        }
        if (device.UsbMatch != UsbMatch.VerifiedPath || Match(device) is not { RequiresPreview: false } target ||
            target.Vendor != device.Vendor || target.Kind != device.Kind || target.Link != device.Link) return null;
        return target is { Vendor: Vendor.Atk, Link: LinkKind.Receiver,
            Collection: { Vid: 0x373b, Pid: 0x1303, Revision: 0x0120 } } ? "ATK ARC 01 ULTIMATE+" : target.Model;
    }

    public static Endpoint Classify(Endpoint device)
    {
        if (device.BatteryProtocol != null || device.AutoReadCandidate || device.Method != BatteryMethod.Unspecified)
            device = device with { BatteryProtocol = null, AutoReadCandidate = false, Method = BatteryMethod.Unspecified };
        // This revision acknowledges the WH80 battery query with FF and no value.
        // A present direct keyboard proves the wired connection only. Keep it out of Match.
        if (device.Link == LinkKind.Usb && Node75Cable(device))
            return device with
            {
                Key = new(device.BusId, LinkKind.Cable), Connection = LinkState.Online,
                Vendor = Vendor.NuPhy, Kind = DeviceKind.Keyboard, Label = NuPhyReceiver.Node75Model,
                PreviewProtocol = false, UsbMatch = UsbMatch.IdentificationOnly
            };

        // NuPhy U1 is shared by several keyboards. A known product string identifies the
        // connection for the picker only. It does not prove the keyboard is awake or
        // enable polling of the receiver, upgrade interface or USB siblings.
        if (NuPhyReceiver.Model(device) is { } model)
            return device with
            {
                Key = new(device.BusId, LinkKind.Receiver, 1),
                Vendor = Vendor.NuPhy, Kind = DeviceKind.Keyboard, Label = model,
                Connection = LinkState.Unknown, SystemPercent = null, SystemCharging = null,
                PreviewProtocol = false, UsbMatch = UsbMatch.IdentificationOnly
            };
        if (Match(device, out var result) is not { } target)
            return ClassifyUsage(result == UsbMatch.Unknown ? device : device with { UsbMatch = result });
        return device with
        {
            Key = device.Key with { Link = target.Link, Slot = target.Link == LinkKind.Receiver ? 1 : null },
            Vendor = target.Vendor, Kind = target.Kind, Label = target.Model,
            PreviewProtocol = target.RequiresPreview, UsbMatch = result,
            FixedReceiverRoles = target.Protocol == HidProtocol.RogReceiver,
            PollSensitive = target.PollSensitive,
            BatteryProtocol = target.Protocol.ToString(),
            Method = BatteryProtocols.MethodOf(target.Protocol),
            AutoReadCandidate = target.AutoReadCandidate && device is
                { SystemPercent: null, UsbProperty: UsbBatteryProperty.NotUsed or UsbBatteryProperty.Missing,
                    Connection: LinkState.Unknown or LinkState.Online, DiscoveryError: Failure.None },
            ReceiverSlots = target.Slots, ListenOnly = IsListenOnly(target.Protocol)
        };
    }

    private static Endpoint ClassifyUsage(Endpoint device)
    {
        // A USB HID usage identifies a function, not its radio, battery or physical identity.
        if (device is not { Link: LinkKind.Usb, Kind: DeviceKind.Other, Interfaces: { Count: > 0 } all })
            return device;
        var kind = DeviceKind.Other;
        foreach (var item in all)
        {
            // Some direct devices expose the battery on a Feature-only collection.
            if (item.InputLength <= 0 && !StandardBatteryAdapter.SupportsFeature(item)) continue;
            var function = FunctionOf(item);
            if (function == DeviceKind.Other) continue;
            if (kind != DeviceKind.Other && kind != function) return device;
            kind = function;
        }
        return kind == DeviceKind.Other ? device : device with { Kind = kind };
    }

    internal static DeviceKind FunctionOf(HidInterface port) => FunctionOf(port.Page, port.Usage);

    internal static DeviceKind FunctionOf(ushort page, ushort usage) => (page, usage) switch
    {
        (1, 2) => DeviceKind.Mouse,
        (1, 4 or 5) => DeviceKind.Gamepad,
        (1, 6 or 7) => DeviceKind.Keyboard, // Keyboard / Keypad
        (0x0b, 5) or (0x0c, 5) => DeviceKind.Headset, // Telephony Headset / Consumer Headphone
        _ => DeviceKind.Other
    };

    public static StatusRequest Request(HidTarget target, StatusQuery query) => target.Protocol switch
    {
        _ when BatteryProtocols.RefusedRevision(target.Collection.Vid, target.Collection.Pid,
            target.Collection.Revision) => throw new DeviceException(Failure.Unsupported),
        _ when BatteryProtocols.Find(target.Protocol) is { } plan => plan.Build(target, query),
        // Revalidate the single-report requirement on the handle that will actually
        // send the query, even when an interface was replaced after enumeration.
        HidProtocol.CompX when target.AutoReadCandidate && target.Link == LinkKind.Cable &&
            query == StatusQuery.Battery => CompX.Request(query) with { ExpectedReport = 8 },
        HidProtocol.CompX when target.Link == LinkKind.Receiver || query == StatusQuery.Battery => CompX.Request(query),
        HidProtocol.CompXSingle when query == StatusQuery.Battery => CompX.Request(query),
        HidProtocol.CompXControl when target.Link == LinkKind.Receiver =>
            CompX.Request(query) with { Exchange = HidExchange.SetOutput },
        HidProtocol.SonixLevel or HidProtocol.SonixInfo or HidProtocol.SonixPage or HidProtocol.SonixWide
            when query == StatusQuery.Battery => Sonix.Request(target.Protocol),
        HidProtocol.MchoseGlw or HidProtocol.SemicoKeyboard
            when query == StatusQuery.Battery => KeyboardStatus.Request(target.Protocol),
        HidProtocol.MchoseInfo when query == StatusQuery.Battery => MchoseInfo.Request(),
        HidProtocol.ByShared or HidProtocol.ByKeyboard or HidProtocol.ByControl
            when query == StatusQuery.Battery => ByKeyboard.Request(target.Protocol),
        HidProtocol.ByV4 when query == StatusQuery.Battery => ByV4.Request(),
        HidProtocol.Keychron8K when query == StatusQuery.Battery => Keychron.Request(target),
        HidProtocol.Aerox or HidProtocol.Aerox2 or HidProtocol.Nova5 or HidProtocol.Nova7 or
            HidProtocol.NovaHub or HidProtocol.GameBuds or HidProtocol.Arctis7Plus
            when query == StatusQuery.Battery => SteelSeries.Request(target),
        _ when IsListenOnly(target.Protocol) && query == StatusQuery.Battery => PassiveStatus.Listen(target.Protocol),
        HidProtocol.CounterBoard or HidProtocol.VgnBoard or HidProtocol.CherryBoard or HidProtocol.CherryBoard2 or
            HidProtocol.Aula8K when query == StatusQuery.Battery => BoardStatus.Request(target.Protocol),
        HidProtocol.AtkN9 or HidProtocol.NovaStation or HidProtocol.MHub or HidProtocol.MchoseV9 or
            HidProtocol.MchoseMc or HidProtocol.BragiAudio or HidProtocol.Hecate
            when query == StatusQuery.Battery =>
            HeadsetStatus.Request(target.Protocol),
        HidProtocol.RazerAudio => RazerAudio.Request(target, query),
        HidProtocol.RogAudio => RogAudio.Request(target, query),
        HidProtocol.RogReceiver => RogReceiver.Request(target, query),
        HidProtocol.RogDirect when query == StatusQuery.Battery => RogDirect.Request(target),
        HidProtocol.VgnKc2 when query == StatusQuery.Battery => Keychron.Power(),
        HidProtocol.HecateG5M when query == StatusQuery.Battery => HecateMouse.Request(),
        HidProtocol.CenturionF2 when query == StatusQuery.Battery => CenturionF2.Request(),
        HidProtocol.Slipstream when query == StatusQuery.Battery => Slipstream.Request(target.Collection.Pid),
        HidProtocol.Centurion when query == StatusQuery.Battery => Centurion.Request(target.Collection.Pid),
        HidProtocol.Flydigi when query == StatusQuery.Battery => Flydigi.Request(target.Collection.Pid),
        HidProtocol.Retro87 when query == StatusQuery.Battery => Retro87.Request(target.Link == LinkKind.Receiver),
        HidProtocol.GameSirInfo or HidProtocol.GameSirNova when query == StatusQuery.Battery => GameSir.Request(target.Protocol),
        HidProtocol.CloudClassic => HyperX.Classic(query),
        HidProtocol.Haste2 or HidProtocol.Pulsefire or HidProtocol.CloudIII or HidProtocol.CloudAlpha or
        HidProtocol.CloudFlight2 when query == StatusQuery.Battery => HyperX.Request(target),
        HidProtocol.Aurora when query == StatusQuery.Battery => Aurora.Request(),
        HidProtocol.NuPhy when query == StatusQuery.Battery => NuPhyWh80.Request(),
        HidProtocol.Evision when query == StatusQuery.Battery => Evision.Request(target.Link),
        _ => throw new DeviceException(Failure.Unsupported)
    };
}
