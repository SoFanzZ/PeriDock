using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Early Quantum receivers expose two read-only Feature IDs. No input stream,
// output packet or setup command is needed. USB power alone is not charging proof.
internal static class QuantumLegacy
{
    internal const byte Link = 0x68;
    internal const byte Level = 0x49;

    internal static IEnumerable<HidProfile> Profiles()
    {
        foreach (var (pid, name) in new (ushort, string)[]
                 { (0x206b, "350"), (0x2115, "360"), (0x205c, "610"), (0x2069, "810") })
        {
            string model = $"JBL Quantum {name} Wireless";
            yield return new(0x0ecb, pid, null, [model], model, DeviceKind.Headset, LinkKind.Receiver,
                HidProtocol.QuantumLegacy, new(1, (ushort)(pid == 0x2115 ? 1 : 0), 0, 0, 2, pid == 0x206b ? 3 : 5),
                "taskbar-family", Capabilities: Capability.Percent);
        }
    }

    internal static bool Compatible(HidInterface port) =>
        port is { Vid: 0x0ecb, FeatureLength: >= 2 and <= 256 } && port switch
        {
            { Pid: 0x206b, Interface: 3, Page: 1, Usage: 0 } => true,
            { Pid: 0x2115, Interface: 5, Page: 1, Usage: 0 or 1 } => true,
            { Pid: 0x205c or 0x2069, Interface: 5 } => port is { Page: 1, Usage: 0 or 1 }
                or { Page: 12, Usage: 1 } or { Page: >= 0xff00 },
            _ => false
        };

    internal static HidInterface? Select(IReadOnlyList<HidInterface> all, out bool ambiguous)
    {
        ambiguous = false;
        HidInterface? result = null;
        foreach (var port in all)
        {
            if (!Compatible(port)) continue;
            if (result != null) { ambiguous = true; return null; }
            result = port;
        }
        return result;
    }

    // Payload names the two IDs for the reviewer. It is never transmitted.
    internal static StatusRequest Request(HidTarget target)
    {
        if (!Compatible(target.Collection)) throw new DeviceException(Failure.Unsupported);
        return new(HidExchange.ReadFeatures, [Link, Level], 2,
            r => r.Span is [Level, <= 100]);
    }

    internal static bool Fits(HidInterface port, StatusRequest request) => Compatible(port) &&
        request is { Exchange: HidExchange.ReadFeatures, Payload: [Link, Level], ReplyLength: 2,
            FollowUp: null, FeatureLayout: null, ExpectedReport: null };

    internal static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now) =>
        frame is [Level, <= 100]
            ? Observation.Report(new Cell(Cell.Main, frame[1], null, Origin.VendorHid, now, now, ChargeState.Unknown))
            : Observation.Fault(Failure.InvalidReport);
}
