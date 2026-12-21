using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// The platform accepts only named, catalogued status queries; there is no "send arbitrary bytes" API.
public enum StatusQuery { ReceiverLink, Battery }
public enum HidExchange { Output, Feature }
public enum HidProtocol { CompX, Aurora, NuPhy, Evision }
public sealed record HidTarget(HidProtocol Protocol, HidInterface Collection, string Model,
    Vendor Vendor, DeviceKind Kind, LinkKind Link)
{
    public bool RequiresPreview => Protocol != HidProtocol.CompX;
}
public sealed record StatusRequest(HidExchange Exchange, byte[] Payload, int ReplyLength,
    Func<ReadOnlyMemory<byte>, bool> IsReply);

public interface IStatusTransport
{
    IDisposable? Claim(Endpoint endpoint) => null;
    Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token);
}

public static class HidCatalog
{
    public static HidTarget? Match(Endpoint device)
    {
        var all = device.Interfaces;
        if (device.IsBluetooth || all is null || all.Count == 0) return null;
        var first = all[0];
        if (all.Any(i => i.Vid != first.Vid || i.Pid != first.Pid || i.Revision != first.Revision)) return null;

        // A second matching collection is ambiguous. Never fall back to another endpoint.
        HidInterface? Unique(int page, int usage)
        {
            var matches = all.Where(c => c.Page == page && c.Usage == usage).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        if (first is { Vid: 0x373B, Pid: 0x1303, Revision: 0x0120 }
            && device.Name.Equals("Wireless mouse 8k dongle-M", StringComparison.OrdinalIgnoreCase)
            && Unique(0xff04, 2) is { Interface: 1, FeatureLength: 8 }
            && Unique(0xff02, 2) is { Interface: 1, InputLength: 17, OutputLength: 17, FeatureLength: 0 } channel)
            return new(HidProtocol.CompX, channel, "无线鼠标 · ATK 接收器 M", Vendor.Atk, DeviceKind.Mouse, LinkKind.Receiver);

        // A family substring can also match a different model, e.g. X10 or MAYA M.
        var model = device.Name.ToUpperInvariant();
        if (first is { Vid: 0x373E, Pid: 0x001E or 0x001C } &&
            model is "LAMZU MAYA X" or "LAMZU MAYA X 8K DONGLE" &&
            Unique(0xffff, 0) is { Interface: 2, FeatureLength: 65 } aurora)
            return new(HidProtocol.Aurora, aurora, "LAMZU Maya X", Vendor.Lamzu, DeviceKind.Mouse,
                first.Pid == 0x001E ? LinkKind.Receiver : LinkKind.Cable);

        if (first is { Vid: 0x19F5, Pid: 0xA011, Revision: 0x0116 } &&
            model is "NUPHY WH80" or "WH80" &&
            Unique(1, 0) is { Interface: 1, InputLength: 65, OutputLength: 65 } wh80)
            return new(HidProtocol.NuPhy, wh80, "NuPhy WH80", Vendor.NuPhy, DeviceKind.Keyboard, LinkKind.Cable);

        if (first is { Vid: 0x373B, Pid: 0x108B or 0x108C } &&
            model is "ATK X1 ULTIMATE" or "X1 ULTIMATE" or "ATK X1" or "X1" &&
            Unique(first.Pid == 0x108C ? 0xffb3 : 0xffb2, 1) is { InputLength: 64, OutputLength: 64 } x1)
            return new(HidProtocol.Evision, x1, "ATK X1 Ultimate", Vendor.Atk, DeviceKind.Mouse,
                first.Pid == 0x108C ? LinkKind.NearLink : LinkKind.Cable);

        return null;
    }

    public static Endpoint Classify(Endpoint device)
    {
        if (Match(device) is not { } target) return device;
        return device with
        {
            Key = device.Key with { Link = target.Link, Slot = target.Link == LinkKind.Receiver ? 1 : null },
            Vendor = target.Vendor, Kind = target.Kind, Label = target.Model,
            PreviewProtocol = target.RequiresPreview
        };
    }

    public static StatusRequest Request(HidTarget target, StatusQuery query) => target.Protocol switch
    {
        HidProtocol.CompX => CompX.Request(query),
        HidProtocol.Aurora when query == StatusQuery.Battery => Aurora.Request(),
        HidProtocol.NuPhy when query == StatusQuery.Battery => NuPhyWh80.Request(),
        HidProtocol.Evision when query == StatusQuery.Battery => Evision.Request(target.Link),
        _ => throw new DeviceException(Failure.Unsupported)
    };
}
