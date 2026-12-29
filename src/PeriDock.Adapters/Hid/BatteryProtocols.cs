using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// A profile selects compiled behavior. It never supplies code, a transport,
// authorization or outbound bytes. Native mailboxes do not accept raw queries.
internal delegate Observation FrameDecoder(HidTarget target, ReadOnlyMemory<byte> frame, DateTimeOffset now);
internal delegate Task<Observation> StatusSequence(IStatusTransport transport, Endpoint device, HidTarget target,
    TimeProvider clock, CancellationToken token);

internal sealed record StatusProtocol(HidProtocol Id, BatteryMethod Method,
    Func<HidTarget, StatusQuery, StatusRequest> Build,
    FrameDecoder? Decode = null, StatusSequence? Sequence = null,
    Func<HidProfile, bool>? ReviewedCable = null, bool SingleOnCable = false, int ReplayBytes = 0)
{
    public BatteryMethod MethodFor(LinkKind link) =>
        SingleOnCable && link == LinkKind.Cable ? BatteryMethod.StatusReport : Method;
}

internal sealed record FeatureProtocol(string Name, BatteryMethod Method,
    Func<Endpoint, HidInterface?> Select, Func<BatteryFeature, BatteryFeatureSample, DateTimeOffset, Observation> Decode);

internal static partial class BatteryProtocols
{
    internal static FeatureProtocol Standard { get; } = new("StandardHid", BatteryMethod.StandardFeature,
        StandardBatteryAdapter.SelectField, StandardBatteryAdapter.Decode);

    // The enum is dense. Build this table once without touching HidCatalog's
    // product index (that index can itself request a protocol during startup).
    private static readonly StatusProtocol?[] Registry = BuildRegistry();

    public static StatusProtocol? Find(HidProtocol id) =>
        (uint)id < (uint)Registry.Length ? Registry[(int)id] : null;

    public static BatteryMethod MethodOf(HidProtocol id, LinkKind link) =>
        Find(id)?.MethodFor(link) ?? BatteryMethod.Unspecified;

    private static StatusProtocol?[] BuildRegistry()
    {
        var slots = new StatusProtocol?[Enum.GetValues<HidProtocol>().Length];
        void Add(StatusProtocol plan)
        {
            int i = (int)plan.Id;
            if ((uint)i >= (uint)slots.Length || slots[i] != null ||
                (plan.Sequence == null) == (plan.Decode == null) ||
                plan.Sequence != null && plan.Method != BatteryMethod.StatusSequence ||
                plan.SingleOnCable && plan.Method != BatteryMethod.StatusSequence ||
                plan.ReplayBytes is < 0 or > 1024 ||
                plan.ReplayBytes > 0 && (plan.Decode == null || plan.Method == BatteryMethod.StatusSequence) ||
                plan.Method is not (BatteryMethod.StatusReport or BatteryMethod.StatusSequence or BatteryMethod.PassiveReport))
                throw new InvalidOperationException($"Invalid protocol registration {plan.Id}.");
            slots[i] = plan;
        }
        RegisterFrames(Add);
        RegisterSessions(Add);
        if (Array.IndexOf(slots, null) >= 0)
            throw new InvalidOperationException("A HID protocol has no implementation.");
        return slots;
    }

    // One decoded reply. Some protocols validate follow-up exchanges inside
    // the transport. They still expose only the battery operation here.
    private static void RegisterFrames(Action<StatusProtocol> add)
    {
        void Frames(HidProtocol[] ids, Func<HidTarget, StatusRequest> request, FrameDecoder decode,
            BatteryMethod method = BatteryMethod.StatusReport, bool singleOnCable = false,
            Func<HidProfile, bool>? reviewedCable = null, int replayBytes = 0)
        {
            StatusRequest Build(HidTarget target, StatusQuery query) => query == StatusQuery.Battery
                ? request(target) : throw new DeviceException(Failure.Unsupported);
            foreach (var id in ids)
                add(new(id, method, Build, Decode: decode, ReviewedCable: reviewedCable, SingleOnCable: singleOnCable,
                    ReplayBytes: replayBytes));
        }

        // Opt into offline evidence review explicitly. The byte count describes a
        // single incoming status frame, never a transport or an outbound command.
        foreach (var protocol in SharedBattery.Protocols)
            Frames([protocol], SharedBattery.Request, (t, r, now) => SharedBattery.Decode(t, r.Span, now));
        Frames([HidProtocol.HecateRadio, HidProtocol.BlkRadio, HidProtocol.XiberiaRadio, HidProtocol.QuantumRadio,
            HidProtocol.AstroBase, HidProtocol.CloudFlight, HidProtocol.CloudAlpha2],
            RadioHeadsets.Request, RadioHeadsets.Decode);
        Frames([HidProtocol.QuantumLegacy], RadioHeadsets.Request, RadioHeadsets.Decode, BatteryMethod.StatusSequence);

        // The offline reviewer accepts only drivers with explicit payload lengths.
        Frames([HidProtocol.RapooVt], Rapoo.Listen,
            (t, r, now) => Rapoo.Decode(t, r.Span, now), BatteryMethod.PassiveReport, replayBytes: 19);
        void Listen(HidProtocol id, int replayBytes = 0) => Frames([id],
            t => PassiveStatus.Listen(t.Protocol), (t, r, now) => PassiveStatus.DecodeFrame(t, r.Span, now),
            BatteryMethod.PassiveReport, replayBytes: replayBytes);
        Listen(HidProtocol.RapooLegacy, 7);
        Listen(HidProtocol.Incott);
        Listen(HidProtocol.AulaG9, 64);
        Listen(HidProtocol.InphicKp);
        Listen(HidProtocol.MchoseTurbo);
        Listen(HidProtocol.AjazzNearLink);

        Frames([HidProtocol.NinjaStatus], t => NinjaForce.Request(t, StatusQuery.Battery),
            (t, r, now) => NinjaForce.DecodeStatus(t, r.Span, now), reviewedCable: NinjaForce.ReviewedCable, replayBytes: 32);
        Frames([HidProtocol.RogDirect], RogDirect.Request,
            (t, r, now) => RogDirect.Decode(t, r.Span, now), reviewedCable: RogDirect.IsReviewedLayout);
        Frames([HidProtocol.CompXSingle], _ => CompX.Request(StatusQuery.Battery),
            (_, r, now) => CompX.Decode(r.Span, now));
        Frames([HidProtocol.SonixLevel, HidProtocol.SonixInfo, HidProtocol.SonixPage, HidProtocol.SonixWide],
            t => t.InputQuery && t.AutomaticRead ? Sonix.ShortStatus() : Sonix.Request(t.Protocol),
            (t, r, now) => t.InputQuery && t.AutomaticRead ? Sonix.DecodeShort(r.Span, now) :
                Sonix.Decode(t.Protocol, r.Span, now, t.StatusProduct));
        Frames([HidProtocol.HecateG5M], _ => HecateMouse.Request(), (_, r, now) => HecateMouse.Decode(r.Span, now));
        Frames([HidProtocol.MchoseInfo], _ => MchoseInfo.Request(),
            (t, r, now) => MchoseInfo.Decode(t, r.Span, now), reviewedCable: MchoseInfo.ReviewedCable);
        Frames([HidProtocol.MchoseGlw, HidProtocol.SemicoKeyboard], t => KeyboardStatus.Request(t.Protocol),
            (t, r, now) => KeyboardStatus.Decode(t.Protocol, r.Span, now));
        Frames([HidProtocol.ByKeyboard, HidProtocol.ByControl], t => ByKeyboard.Request(t.Protocol),
            (t, r, now) => ByKeyboard.Decode(t.Protocol, r.Span, now));
        Frames([HidProtocol.ByShared], t => ByKeyboard.Request(t.Protocol),
            (t, r, now) => ByKeyboard.Decode(t.Protocol, r.Span, now), BatteryMethod.StatusSequence);
        Frames([HidProtocol.ByV4], _ => ByV4.Request(), (_, r, now) => ByV4.Decode(r.Span, now),
            reviewedCable: ByV4.ReviewedCable, replayBytes: 64);
        Frames([HidProtocol.Keychron8K], Keychron.Request, DecodeKeychron,
            BatteryMethod.StatusSequence, singleOnCable: true, reviewedCable: Keychron.ReviewedCable);
        Frames([HidProtocol.VgnKc2], _ => Keychron.Power(), DecodeKeychron, reviewedCable: HidCatalog.ReviewedKc2Cable);
        Frames([HidProtocol.CounterBoard, HidProtocol.VgnBoard, HidProtocol.CherryBoard, HidProtocol.CherryBoard2],
            t => BoardStatus.Request(t.Protocol), (t, r, now) => BoardStatus.Decode(t, r.Span, now),
            reviewedCable: BoardStatus.ReviewedCable);
        Frames([HidProtocol.Aula8K], BoardStatus.AulaRequest,
            (t, r, now) => BoardStatus.Decode(t, r.Span, now), BatteryMethod.StatusSequence);
        Frames([HidProtocol.Retro87], t => Retro87.Request(t.Link == LinkKind.Receiver),
            (_, r, now) => Retro87.Decode(r.Span, now), BatteryMethod.StatusSequence, singleOnCable: true,
            reviewedCable: Retro87.ReviewedCable);
        Frames([HidProtocol.Aurora], Aurora.Request, (t, r, now) => Aurora.Decode(t, r.Span, now),
            reviewedCable: Aurora.ReviewedCable);
        Frames([HidProtocol.DriverCore], DriverCore.Request, (t, r, now) => DriverCore.Decode(t, r.Span, now));
        Frames([HidProtocol.NuPhy], _ => NuPhyWh80.Request(), (_, r, now) => NuPhyWh80.Decode(r.Span, now));
        Frames([HidProtocol.Evision], t => Evision.Request(t.Link), (t, r, now) => Evision.Decode(r.Span, t.Link, now),
            reviewedCable: Evision.ReviewedCable);

        Frames([HidProtocol.Aerox, HidProtocol.Aerox2, HidProtocol.Nova5, HidProtocol.Nova7, HidProtocol.NovaHub,
                HidProtocol.GameBuds, HidProtocol.Arctis7Plus], SteelSeries.Request,
            (t, r, now) => SteelSeries.Decode(t, r.Span, now), reviewedCable: SteelSeries.ReviewedCable);
        Frames([HidProtocol.AtkN9, HidProtocol.NovaStation, HidProtocol.MHub, HidProtocol.MchoseV9, HidProtocol.MchoseMc,
                HidProtocol.BragiAudio, HidProtocol.Hecate], t => HeadsetStatus.Request(t.Protocol),
            (t, r, now) => HeadsetStatus.Decode(t.Protocol, r.Span, now));
        Frames([HidProtocol.Haste2, HidProtocol.Pulsefire, HidProtocol.CloudIII, HidProtocol.CloudAlpha,
                HidProtocol.CloudFlight2], HyperX.Request, (t, r, now) => HyperX.Decode(t.Protocol, r, now),
            BatteryMethod.StatusSequence, singleOnCable: true, reviewedCable: HyperX.ReviewedCable);
        Frames([HidProtocol.CenturionF2], _ => CenturionF2.Request(),
            (_, r, now) => CenturionF2.Decode(r.Span, now), BatteryMethod.StatusSequence);
        Frames([HidProtocol.Slipstream], t => Slipstream.Request(t.Collection.Pid),
            (t, r, now) => Slipstream.Decode(t.Collection.Pid, r.Span, now), BatteryMethod.StatusSequence);
        Frames([HidProtocol.Centurion], t => Centurion.Request(t.Collection.Pid),
            (t, r, now) => Centurion.Decode(t.Collection.Pid, r.Span, now), BatteryMethod.StatusSequence);
        Frames([HidProtocol.Flydigi], t => Flydigi.Request(t.Collection.Pid),
            (t, r, now) => Flydigi.Decode(t.Collection.Pid, r.Span, now));
        Frames([HidProtocol.GameSirInfo, HidProtocol.GameSirNova], t => GameSir.Request(t.Protocol),
            (t, r, now) => GameSir.Decode(t.Protocol, r.Span, now));

        static Observation DecodeKeychron(HidTarget target, ReadOnlyMemory<byte> frame, DateTimeOffset now) =>
            Keychron.Decode(frame.Span, now, (target.Capabilities & Capability.Charging) != 0);
    }

    // The tested cable 0028 and receiver 0043 did not return usable battery data.
    // No new vendor operation can inherit access by reusing a product name.
    internal static bool RefusedRevision(ushort vid, ushort pid, ushort revision) =>
        (vid, pid, revision) is (0x19f5, 0x1030, 0x0028) or (0x19f5, 0x2620, 0x0043);

    // These identities also have a stricter policy for automatic standard reads.
    internal static bool RestrictedIdentity(ushort vid, ushort pid) =>
        vid == 0x19f5 && pid is 0x1030 or 0x2620 or 0x3247;
}
