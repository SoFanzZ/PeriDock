using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class RazerStatus
{
    internal static bool ReviewedLayout(HidProfile profile) =>
        profile.ReviewedForAutomatic && Catalog.TryGetValue(profile.Pid, out var approved) && profile == approved;

    private static bool HasMailbox(HidInterface port) =>
        port is { Vid: 0x1532, UnnumberedFeature: true, FeatureLength: Size, OutputLength: 0,
            DirectionalReports: null, DedicatedReport: null or 0 } &&
        Catalog.TryGetValue(port.Pid, out var profile) && profile.ReviewedForAutomatic &&
        (port.Pid is 0x00e5 or 0x00e6
            ? port is { Page: 0x0c, Usage: 1, Interface: 3, InputLength: 0 }
            : port is { Page: 1, Usage: 2, Interface: 0, PointerReport: null or 0 } &&
              (port.InputLength == 9 || port is { Pid: 0x007a, InputLength: 14 }));

    internal static bool AutomaticChannel(HidInterface port, IReadOnlyList<HidInterface> all) =>
        HasMailbox(port) && Isolated(port, all, out _, out _);

    // The optional MI01 pointer comes from a composite keyboard collection.
    // It can neither provide the battery nor cause an activity-triggered read.
    internal static bool HasAuxiliaryPointer(HidInterface channel, IReadOnlyList<HidInterface> all) =>
        Isolated(channel, all, out bool auxiliary, out _) && auxiliary;

    internal static bool HasAuxiliaryConsumer(HidInterface channel, IReadOnlyList<HidInterface> all) =>
        channel.Page == 0x0c && Isolated(channel, all, out _, out bool media) && media;

    private static bool ReviewedAuxiliary(ushort pid) => pid is
        0x007d or 0x0090 or 0x009a or 0x009c or 0x009f or 0x00a6 or 0x00a8 or 0x00ab or 0x00b0 or
        0x00b4 or 0x00b7 or 0x00b8 or 0x00b9 or 0x00bf or 0x00c1 or 0x00c3 or 0x00c5 or
        0x00c8 or 0x00cd or 0x00d1 or 0x00d4 or 0x00d7 or 0x00db or 0x00df;

    private static bool Isolated(HidInterface port, IReadOnlyList<HidInterface> all, out bool auxiliary, out bool media)
    {
        auxiliary = media = false;
        if (port.Vid != 0x1532) return false;
        bool v4 = port.Pid is 0x00e5 or 0x00e6;
        bool mailbox = false, legacyMedia = false, vendor = false;
        HidInterface? primary = null, secondary = null;
        foreach (var item in all)
        {
            if (item.Vid != port.Vid || item.Pid != port.Pid || item.Revision != port.Revision ||
                string.IsNullOrEmpty(item.HandleKey) || item is { Page: 1, Usage: 4 or 5 }) return false;
            if (item.HandleKey == port.HandleKey)
            {
                if (mailbox || item != port) return false;
                mailbox = true;
            }
            else if (item.FeatureLength == Size) return false;
            else if (v4 && item is { Page: 0x0c, Usage: 1 })
            {
                if (!legacyMedia && item is { Interface: 0, InputLength: 3, OutputLength: 0, FeatureLength: 0 })
                    legacyMedia = true;
                else if (!media && item is { Interface: 1, CollectionNumber: null or 3,
                             InputLength: 16, OutputLength: 0, FeatureLength: 0 })
                    media = true;
                else return false;
            }
            else if (v4 && item is { Page: 0xff13, Usage: 1 })
            {
                if (vendor || item is not { Interface: 4, InputLength: 62, OutputLength: 62, FeatureLength: 62 })
                    return false;
                vendor = true;
            }

            if (item is not { Page: 1, Usage: 2 }) continue;
            if (item is { Interface: 0, InputLength: > 0, OutputLength: 0, PointerReport: null or 0 })
            {
                if (primary != null) return false;
                primary = item;
            }
            else if (item is { Interface: 1, InputLength: 9, OutputLength: 0, FeatureLength: 0,
                         CollectionNumber: null or 2, PointerReport: 10 })
            {
                if (secondary != null) return false;
                secondary = item;
            }
            else return false;
        }
        if (!mailbox || primary == null) return false;
        if (v4 && (port is not { Page: 0x0c, Usage: 1, Interface: 3, InputLength: 0,
                OutputLength: 0, FeatureLength: Size } || primary is not { InputLength: 9, FeatureLength: 0 })) return false;
        if (!v4 && (primary != port || port.FeatureLength != Size)) return false;
        if (v4 && (legacyMedia || media || secondary != null) && (!media || !vendor)) return false;
        if (secondary == null) return true;
        if (primary.InputLength != 9 ||
            (primary.InputSourceAlias ?? primary.HandleKey) == (secondary.InputSourceAlias ?? secondary.HandleKey))
            return false;
        // Viper V4 exposes an extra vendor interface. Check its shape only.
        // It must never be used for a request or as a fallback.
        auxiliary = v4 || ReviewedAuxiliary(port.Pid);
        return auxiliary;
    }

    internal static bool AdmitsAutomaticRead(HidTarget target) => target is
        { AutomaticRead: true, AutoReadCandidate: true, RequiresPreview: true, Protocol: HidProtocol.RazerFeature,
          Kind: DeviceKind.Mouse, PushOnly: false, PollSensitive: false, Companion: null, Slots: 0 } &&
        HasMailbox(target.Collection) && Catalog[target.Collection.Pid] is { } profile &&
        profile.Model == target.Model && profile.Link == target.Link &&
        target.RespondingToInput == (target.Link == LinkKind.Receiver);
}
