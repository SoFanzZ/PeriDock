using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Quantum HIDV3: device-info GET 000D only. The FF12 collection carries
// separate input (86), output (87) and Feature (88) reports. We never use
// report 87. Commands for the older HIDV1 headsets are incompatible.
internal static class QuantumStatus
{
    internal static readonly (ushort Radio, ushort Cable, string Model)[] Models =
    [
        (0x2125, 0x2126, "JBL Quantum 650 Wireless"), (0x213b, 0x213d, "JBL Quantum 650X Wireless"),
        (0x2127, 0x2128, "JBL Quantum 950 Wireless"), (0x213e, 0x2140, "JBL Quantum 950X Wireless"),
        (0x218d, 0x218e, "JBL Quantum 520 Wireless"), (0x21a7, 0x21a9, "JBL Quantum 520X Wireless"),
        (0x219a, 0x219b, "JBL Quantum 850 Wireless")
    ];
    internal static HidShape Channel => new(0xff12, 1, 64, 64, 64);
    internal static StatusReportPair Reports => new(0x87, 0x86);
    private static ReadOnlySpan<byte> Header => [0x88, 0, 0xdd, 1, 0, 1, 0, 2, 0, 0x0d, 0];

    // The top-level usage varies. Only accept a single FF12 collection.
    internal static HidInterface? Select(IReadOnlyList<HidInterface> ports, out bool ambiguous)
    {
        ambiguous = false;
        HidInterface? selected = null;
        foreach (var port in ports)
        {
            if (port.Page != 0xff12) continue;
            if (selected != null) { ambiguous = true; return null; }
            selected = port;
        }
        return selected is { Vid: 0x0ecb, InputLength: 64, OutputLength: 64, FeatureLength: 64 }
            ? selected : null;
    }

    internal static bool Fits(HidInterface port, StatusRequest query) =>
        port is { Vid: 0x0ecb, Page: 0xff12, InputLength: 64, OutputLength: 64, FeatureLength: 64,
            DirectionalReports: { Input: 0x86, Output: 0x87 }, DedicatedReport: null, SharedReports: null } &&
        Array.Exists(Models, m => m.Radio == port.Pid || m.Cable == port.Pid) &&
        query is { Exchange: HidExchange.FeatureInput, ReplyLength: 64, Payload.Length: 64, FollowUp: null } &&
        query.FeatureLayout == new FeatureReportLayout(0x88, 64) &&
        query.Payload.AsSpan().StartsWith(Header) && !query.Payload.AsSpan(Header.Length).ContainsAnyExcept((byte)0);

    internal static StatusRequest Request()
    {
        var bytes = new byte[64];
        Header.CopyTo(bytes);
        return new(HidExchange.FeatureInput, bytes, 64, reply => Matches(reply.Span))
            { FeatureLayout = new(0x88, 64), ExchangeLimit = 1 };
    }

    internal static bool Matches(ReadOnlySpan<byte> data) =>
        data is [0x86, 0, 0xdd, 1, 0, 1, _, _, _, _, < 0x80, 0x0d, 0, 1, 0, _, ..] &&
        data.Length == 64 && (data[15] & 0x7f) <= 100;
}
