using System.Collections.Frozen;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// The registry holds compiled functions only. Profiles cannot supply code, commands,
// authorization flags or a transport. Standard HID uses its own restricted reader.
internal delegate Observation FrameDecoder(HidTarget target, ReadOnlySpan<byte> frame, DateTimeOffset now);
internal delegate Task<Observation> StatusSequence(IStatusTransport transport, Endpoint device, HidTarget target,
    TimeProvider clock, CancellationToken token);

internal sealed record StatusProtocol(HidProtocol Id, BatteryMethod Method,
    Func<HidTarget, StatusQuery, StatusRequest> Build,
    FrameDecoder? Decode = null, StatusSequence? Sequence = null,
    Func<HidProfile, bool>? ReviewedCable = null);

internal sealed record FeatureProtocol(string Name, BatteryMethod Method,
    Func<Endpoint, HidInterface?> Select, Func<BatteryFeature, BatteryFeatureSample, DateTimeOffset, Observation> Decode);

internal static class BatteryProtocols
{
    internal static FeatureProtocol Standard { get; } = new("StandardHid", BatteryMethod.StandardFeature,
        StandardBatteryAdapter.SelectField, StandardBatteryAdapter.Decode);

    private static readonly FrozenDictionary<HidProtocol, StatusProtocol> Registry = new StatusProtocol[]
    {
        new(HidProtocol.NinjaStatus, BatteryMethod.StatusReport, NinjaForce.Request,
            Decode: NinjaForce.DecodeStatus, ReviewedCable: NinjaForce.ReviewedCable),
        new(HidProtocol.NinjaPower, BatteryMethod.StatusSequence, NinjaForce.Request, Sequence: NinjaForce.ReadPowerAsync),
        new(HidProtocol.RapooVt, BatteryMethod.PassiveReport,
            static (_, query) => query == StatusQuery.Battery ? Rapoo.Listen() : throw new DeviceException(Failure.Unsupported),
            Decode: Rapoo.Decode)
    }.ToFrozenDictionary(item => item.Id);

    public static StatusProtocol? Find(HidProtocol id) => Registry.GetValueOrDefault(id);
    public static BatteryMethod MethodOf(HidProtocol id) => Find(id)?.Method ?? (id is
        HidProtocol.RapooLegacy or HidProtocol.Incott or HidProtocol.AulaG9 or HidProtocol.InphicKp
        ? BatteryMethod.PassiveReport : BatteryMethod.Unspecified);

    // All reviewed methods get their identities from the same catalog as discovery.
    // A new revision of an existing protocol changes a profile and its fixtures only.
    internal static IEnumerable<HidProfile> Profiles()
    {
        foreach (var entry in NinjaForce.Profiles().Concat(Rapoo.Profiles()))
        {
            if (Find(entry.Protocol) is not { } plan ||
                (plan.Sequence != null) != (plan.Method == BatteryMethod.StatusSequence) ||
                (plan.Decode == null) != (plan.Sequence != null) ||
                RestrictedIdentity(entry.Vid, entry.Pid))
                throw new InvalidOperationException("Invalid battery protocol registration.");
            yield return entry;
        }
    }

    // The tested cable 0028 and receiver 0043 did not return usable battery data.
    // No new vendor operation can inherit access by reusing a product name.
    internal static bool RefusedRevision(ushort vid, ushort pid, ushort revision) =>
        (vid, pid, revision) is (0x19f5, 0x1030, 0x0028) or (0x19f5, 0x2620, 0x0043);

    // These identities also have a stricter policy for automatic standard reads.
    internal static bool RestrictedIdentity(ushort vid, ushort pid) =>
        vid == 0x19f5 && pid is 0x1030 or 0x2620 or 0x3247;
}
