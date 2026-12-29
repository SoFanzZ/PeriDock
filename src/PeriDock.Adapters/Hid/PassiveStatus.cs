using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// This interface cannot submit output or feature reports. Sessions only exist while the
// caller owns the current session. The platform independently verifies the input collection.
internal interface IPassiveHidTransport
{
    IStatusSubscription Listen(Endpoint endpoint, Action<Observation> update, TimeProvider time, CancellationToken token);
}

internal static class PassiveStatus
{
    internal static IEnumerable<HidProfile> Profiles()
    {
        yield return new(0x093a, 0x522c, null,
            ["incott 8K wireless mouse", "incott 029 pro 8K wireless mouse", "Incott G23"],
            "Incott 8K", DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.Incott,
            new(0xff05, 1, 33, 33, 9, 3), "wdm-584", new(0xff01, 1, 0, 0, 64, 2)) { ReviewedForAutomatic = true };
        foreach (ushort id in new ushort[] { 0x0030, 0x0021 })
            yield return new(0x38a6, id, null, ["AULA G9"], "AULA G9", DeviceKind.Headset, LinkKind.Receiver,
                HidProtocol.AulaG9, new(0xffab, 0, 64, null, null), "aula-g9", Capabilities: Capability.Percent)
                { ReviewedForAutomatic = true };
        // The separate FF01 output collection is an identity check only.
        yield return new(0x1d57, 0xfa65, null, ["Inphic KP 8K"], "英菲克 KP 8K", DeviceKind.Mouse,
            LinkKind.Receiver, HidProtocol.InphicKp, new(0xff00, 1, 5, 0, 0, 2), "vigil-inphic",
            new(0xff01, 2, 64, 64, 0, 2)) { ReviewedForAutomatic = true };
        // FF82 is an identity check, never a second listener. Neither the dock
        // nor the similarly named 6009 model has this reviewed push path.
        yield return Turbo(0x600a, "MCHOSE V9 Turbo+", 506);
        yield return Turbo(0x600d, "MCHOSE V9 Turbo", 897);
        yield return new(0x7768, 0x6426, null, ["AJAZZ AJ159 NearLink", "AJAZZ NearLink"],
            "AJAZZ AJ159 NearLink", DeviceKind.Mouse, LinkKind.NearLink, HidProtocol.AjazzNearLink,
            new(0xffb2, 1, 64, 64, 0, 1), "wdm-3352", new(0xffb3, 1, 10, 10, 0, 1),
            Capabilities: Capability.Percent) { ReviewedForAutomatic = true };
        yield return Legacy(0x1200, "VT9 Air");
        yield return Legacy(0x1205, "VT9 Pro", aliases: ["Rapoo VT9 Pro 4K", "Rapoo VT9Pro 4K"]);
        yield return Legacy(0x1211, "VT9 Pro");
        yield return Legacy(0x1215, "VT3 Pro");
        yield return Legacy(0x1233, "VT1 Pro Max");
        yield return Legacy(0x1235, "VT1 Pro Max");
        yield return Legacy(0x1601, "VT9 Pro", 12, aliases: ["HID MOUSE DEVICE", "HID KEYBOARD DEVICE"]);
        yield return Legacy(0x185a, "VT9 Pro", null);
        yield return Legacy(0x1870, "MT760", null);
        yield return Legacy(0x4415, "VT3 Pro", 10, LinkKind.Cable);
        yield return Legacy(0x4433, "VT1 Pro Max", 10, LinkKind.Cable);
        yield return new(0x24ae, 0x1244, null, ["Rapoo VT3Pro", "Rapoo VT3 Pro Max", "Rapoo VT3Pro Max", "Rapoo Gaming Device"],
            "Rapoo VT3 Pro 系列", DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.RapooLegacy,
            new(0xff00, 2, 7, 7, 0, 1, 10), "wdm-2258") { ReviewedForAutomatic = true };
    }

    private static HidProfile Turbo(ushort id, string name, int issue) =>
        new(0x3837, id, null, [name], name, DeviceKind.Headset, LinkKind.Receiver, HidProtocol.MchoseTurbo,
            new(0xff90, 1, 64, 64, 0, 0), $"wdm-{issue}", new(0xff82, 1, 64, 64, 0, 0))
            { ReviewedForAutomatic = true };

    private static HidProfile Legacy(ushort id, string name, int? sibling = 10,
        LinkKind link = LinkKind.Receiver, params string[] aliases)
    {
        string[] products = ["Rapoo " + name, "Rapoo " + name.Replace(" Pro", "Pro", StringComparison.Ordinal),
            "Rapoo Gaming Device", .. aliases];
        return new(0x24ae, id, null, [.. products.Distinct(StringComparer.OrdinalIgnoreCase)],
            "Rapoo " + name, DeviceKind.Mouse, link, HidProtocol.RapooLegacy,
            new(0xff00, 2, 7, 7, 0, 1, sibling), "rapoo-bb") { ReviewedForAutomatic = true };
    }

    internal static StatusRequest Listen(HidProtocol protocol) => protocol switch
    {
        HidProtocol.Incott => new(HidExchange.Listen, [], 33, p => p.Length == 33 && p.Span[0] == 9),
        HidProtocol.RapooLegacy => new(HidExchange.Listen, [], 7, p => p.Length == 7 &&
            p.Span[0] == 0xbb && p.Span[1] == 0xb0),
        HidProtocol.InphicKp => new(HidExchange.Listen, [], 5, p => KpHeader(p.Span)),
        HidProtocol.AulaG9 => new(HidExchange.Listen, [], 64, p => G9Header(p.Span)),
        HidProtocol.MchoseTurbo => new(HidExchange.Listen, [], 64, p => HeadsetStatus.BlkPush(protocol, p.Span)),
        HidProtocol.AjazzNearLink => new(HidExchange.Listen, [], 64, p => AjazzHeader(p.Span)),
        _ => throw new DeviceException(Failure.Unsupported)
    };

    // Only the battery notification. 06 05 is a solicited info page, 06 FA 02
    // is unrelated traffic, and the receiver's last byte cannot prove charging.
    private static bool AjazzHeader(ReadOnlySpan<byte> data) =>
        data.Length == 64 && data is [6, 0xfa, 3, 0, 0, 3, <= 100, 0 or 1, ..];

    private static bool KpHeader(ReadOnlySpan<byte> p) => p is [3, 0x76, 0x41, _, _];

    private static bool G9Header(ReadOnlySpan<byte> p) => p.Length == 64 &&
        p.StartsWith((ReadOnlySpan<byte>)[0xab, 0x47, 0x4d, 0x86]) && (p[4] == 4 || p[4] == 3 && p[5] == 1);

    internal static TimeSpan QuietInterval(HidTarget target) =>
        target.Protocol == HidProtocol.MchoseTurbo || target.PushOnly && target.Kind == DeviceKind.Headset
            ? TimeSpan.FromMinutes(10) :
        target.Protocol == HidProtocol.AjazzNearLink ||
            target.Protocol == HidProtocol.RapooLegacy && target.Collection.Pid == 0x1870 ? TimeSpan.FromSeconds(75) :
        target.Link == LinkKind.Cable || target.Protocol is HidProtocol.Incott or HidProtocol.ByV4 ? TimeSpan.FromMinutes(5) :
        target.Protocol == HidProtocol.AulaG9 ? TimeSpan.FromSeconds(15) : TimeSpan.FromSeconds(30);

    internal static Observation Decode(HidTarget target, ReadOnlyMemory<byte> data, DateTimeOffset now) =>
        target.PushOnly ? PushBattery.Decode(target, data.Span, now) :
        BatteryProtocols.Find(target.Protocol) is { Method: BatteryMethod.PassiveReport, Decode: { } decode }
            ? decode(target, data, now) : Observation.Fault(Failure.InvalidReport);

    internal static Observation DecodeFrame(HidTarget target, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        int percent;
        var charge = ChargeState.Unknown;
        switch (target.Protocol)
        {
            case HidProtocol.MchoseTurbo:
                return HeadsetStatus.BlkStatus(target.Protocol, data, now, Origin.PassiveHid);
            case HidProtocol.AjazzNearLink when AjazzHeader(data):
                percent = data[6];
                break;
            case HidProtocol.Incott when data.Length == 33 && data[0] == 9:
                percent = data[1] & 0x7f;
                charge = (data[1] & 0x80) != 0 ? ChargeState.Charging : ChargeState.Discharging;
                break;
            case HidProtocol.RapooLegacy when data.Length == 7 && data[0] == 0xbb && data[1] == 0xb0:
                if (data[5] == 0 || data[6] == 0x7f)
                    return Observation.Fault(Failure.Pending, LinkState.NoResponse);
                if (data[5] > 2) return Observation.Fault(Failure.InvalidReport);
                percent = data[6];
                charge = data[5] == 2 ? ChargeState.Charging : ChargeState.Discharging;
                break;
            case HidProtocol.InphicKp when KpHeader(data):
                percent = data[4];
                charge = data[3] switch
                {
                    1 => ChargeState.Discharging, 3 => ChargeState.Charging, _ => ChargeState.Unknown
                };
                break;
            case HidProtocol.AulaG9 when G9Header(data):
                int index = data[4] == 4 ? 5 : 6;
                if (data[index] == 0) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                if (data[index] != 1) return Observation.Fault(Failure.InvalidReport);
                percent = data[index + 1];
                break;
            default: return Observation.Fault(Failure.InvalidReport);
        }
        if (percent > 100) return Observation.Fault(Failure.InvalidReport);
        if (percent == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, percent, null, Origin.PassiveHid, now,
            target.Link == LinkKind.Cable ? null : now, charge));
    }
}
