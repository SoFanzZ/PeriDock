using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class SharedBattery
{
    // Variants of a published I/O layout only. Unknown products still need
    // the full, dedicated fallback fingerprint, including any companion port.
    private static bool KnownIo(HidProfile p) => p is { FamilyMatch: true, Reports: not null } &&
        ById.TryGetValue((p.Vid, p.Pid), out var known) && Array.IndexOf(known, p) >= 0 &&
        p.Protocol is HidProtocol.CompXPower or HidProtocol.BitMouse or HidProtocol.Raigor or
            HidProtocol.EvisionKeys or HidProtocol.EvisionMouse or HidProtocol.EvisionHubKeys or
            HidProtocol.NearMouse or HidProtocol.Iqunix or HidProtocol.Icarus or HidProtocol.AkkoDash or
            HidProtocol.AjazzNl or HidProtocol.LiftElite or HidProtocol.PulseStatus;

    internal static bool FeatureOnly(HidProtocol id) => id is HidProtocol.SinoMouse or HidProtocol.VaxeePower or
        HidProtocol.BeiYing or HidProtocol.Eweadn09 or HidProtocol.PulsarXs or HidProtocol.Telink or HidProtocol.DeluxInfo;

    internal static StatusReportPair? LivePair(HidProfile p, HidInterface port) => p.Protocol switch
    {
        HidProtocol.AjazzNl when port.DedicatedReport == 0x0b => new(0x0b, 0x0b),
        HidProtocol.LiftElite when port.InputLength == 65 && port.OutputLength == 65 => new(0, 0),
        _ => p.Reports
    };

    internal static bool KnownProduct(ushort vid, ushort pid) => ById.ContainsKey((vid, pid));

    // Unnumbered HID includes the leading zero on Windows. Some firmware
    // versions use a different top-level usage on the same vendor page.
    internal static HidInterface? SingleMouseChannel(HidProfile profile, IReadOnlyList<HidInterface> ports, out bool ambiguous)
    {
        ambiguous = false;
        HidInterface? result = null;
        foreach (var p in ports)
        {
            if (p.Page != profile.Channel.Page || profile.Channel.Interface is int mi && mi != p.Interface) continue;
            if (result != null) { ambiguous = true; return null; }
            result = p;
        }
        if (result == null || result.FeatureLength is < 0 or > 1024) return null;
        return profile.Protocol switch
        {
            HidProtocol.KoneAir when result is { InputLength: 65, OutputLength: 65 } => result,
            HidProtocol.MasterStatus when result is { InputLength: 33 or 65, OutputLength: 33 or 65 } => result,
            _ => null
        };
    }

    private static bool IoSize(HidProfile p, int input, int output, int feature) =>
        (p.Channel.Input == input && (p.Channel.Output == output || p.Protocol == HidProtocol.NearMouse && output == 256) ||
         p is { Vid: 0x320f, Pid: 0x226f } && input == 64 && output == 64 ||
         p.Protocol == HidProtocol.LiftElite && input == 65 && output == 65 && feature == 0) &&
        (feature == 0 || feature is >= 2 and <= 1024 && (p.Vid, p.Pid) != (0x373b, 0x111a));

    internal static HidReportIds? ExpectedPair(ushort vid, ushort pid, ushort page, ushort usage,
        int input, int output, int feature)
    {
        if (!ById.TryGetValue((vid, pid), out var group)) return null;
        foreach (var p in group)
            if (KnownIo(p) && p.Channel.Page == page && p.Channel.Usage == usage && IoSize(p, input, output, feature) &&
                !(p.Protocol == HidProtocol.LiftElite && input == 65) && p.Reports is { Input: > 0, Output: > 0 } pair)
                return new(pair.Output, pair.Input);
        return null;
    }

    // A Feature report on a vendor collection does not change the two
    // numbered byte arrays. We never send or fetch that additional Feature.
    internal static HidInterface? Variant(HidProfile p, IReadOnlyList<HidInterface> ports)
    {
        if (!KnownIo(p)) return null;
        var port = (p.Channel with { Input = null, Output = null, Feature = null }).Select(ports, out _);
        return port != null && IoSize(p, port.InputLength, port.OutputLength, port.FeatureLength) ? port : null;
    }

    internal static bool SharedPair(HidProfile p, HidInterface port) =>
        port is { SharedReports: { } actual, DedicatedReport: null, DirectionalReports: null } &&
        (p.Vid, p.Pid) == (port.Vid, port.Pid) && KnownIo(p) &&
        actual == ExpectedPair(port.Vid, port.Pid, port.Page, port.Usage,
            port.InputLength, port.OutputLength, port.FeatureLength);
}
