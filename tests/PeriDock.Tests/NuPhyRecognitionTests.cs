using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class NuPhyRecognitionTests
{
    private static HidInterface Port(string key, int mi, ushort page, ushort usage, int read, int write)
        => new(key, 0x19f5, 0x2620, 1, mi, page, usage, read, write, 0);

    private static readonly HidInterface[] Ports =
    [
        Port("control", 3, 1, 0, 65, 65),
        Port("keyboard", 0, 1, 6, 9, 2),
        Port("extended", 1, 1, 6, 20, 2),
        Port("mouse", 2, 1, 2, 6, 0),
        Port("consumer", 2, 0x0c, 1, 3, 0),
        Port("power", 2, 1, 0x80, 3, 0)
    ];
    private static readonly Endpoint Raw = new(new("u1", LinkKind.Usb), "Air75 V3 Dongle",
        DeviceKind.Other, LinkState.Unknown, Interfaces: Ports);

    [Fact]
    public async Task RecognitionCannotActivateATransportOrCarryAReading()
    {
        var bus = new HidReplay();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var known in NuPhyReceiver.Known)
        {
            Assert.True(names.Add(known.Product));
            Assert.True(known.Issue > 0);
            var device = HidCatalog.Classify(Raw with { Name = known.Product.ToLowerInvariant(),
                SystemPercent = 99, SystemCharging = true, Connection = LinkState.Online });
            Assert.Equal(known.Model, device.Label);
            Assert.Equal(LinkKind.Receiver, device.Link);
            Assert.Equal(DeviceKind.Keyboard, device.Kind);
            Assert.Equal(UsbMatch.IdentificationOnly, device.UsbMatch);
            Assert.False(device.PreviewProtocol);
            Assert.Equal(LinkState.Unknown, device.Connection);
            Assert.Null(device.SystemPercent);
            Assert.Null(device.SystemCharging);
            Assert.Null(device.ConfirmedIdentity);
            Assert.Null(HidCatalog.Match(device));
            Assert.Null(StandardBatteryAdapter.Select(device));
            Assert.Equal(Failure.Unsupported, (await bus.ReadAsync(device)).Error);
        }
        Assert.Empty(bus.Queries);
    }

    [Fact]
    public async Task QmkReceiversDoNotAuthorizePollingOrBorrowTheU1Layout()
    {
        var io = new HidReplay();
        foreach (var item in NuPhyReceiver.Qmk)
        {
            var ports = new[]
            {
                Port("boot", 0, 1, 6, 9, 2),
                Port("extra", 1, 1, 6, 16, item.Model == "NuPhy Air75 V2" ? 0 : 2),
                Port("mouse", 1, 1, 2, 6, 0),
                Port("pan", 1, 1, 0x80, 3, 0),
                Port("consumer", 1, 0x0c, 1, 3, 0),
                Port("vendor", 2, 0xff31, 0x74, 65, 65)
            }.Select(p => p with { Pid = 0x3247 }).ToArray();
            var usb = Raw with { Interfaces = ports, Name = item.Product };
            var match = HidCatalog.Classify(usb);
            Assert.Equal(UsbMatch.IdentificationOnly, match.UsbMatch);
            Assert.Equal(item.Model, match.Label);
            Assert.Equal(LinkState.Unknown, match.Connection);
            Assert.Equal(LinkKind.Receiver, match.Link);
            Assert.False(match.PreviewProtocol);
            Assert.Null(HidCatalog.Match(match));
            Assert.Null(Node75Check.Select(match));
            Assert.Equal(Failure.Unsupported, (await io.ReadAsync(match)).Error);
            Assert.Null(NuPhyReceiver.Model(usb with { Name = "Node 75 LP Dongle" }));
            Assert.Null(NuPhyReceiver.Model(usb with { Interfaces = Ports }));
            Assert.Null(NuPhyReceiver.Model(usb with { Interfaces = ports[1..] }));
            Assert.Null(NuPhyReceiver.Model(usb with { Interfaces = [ports[0] with { Revision = 3 }, .. ports[1..]] }));
        }
        Assert.Empty(io.Queries);
    }

    [Fact]
    public async Task Node75ListenerNeedsTheCompleteLocalRevisionAndDoesNotEnablePolling()
    {
        var ports = Ports.Select(i => i with { Revision = 0x0043 }).ToArray();
        var receiver = HidCatalog.Classify(Raw with { Name = "Node 75 LP Dongle", Interfaces = ports });
        Assert.Equal(ports[0], Node75Check.Select(receiver));
        Assert.Equal(ports[0], Node75Check.Select(receiver with { Interfaces = ports.Reverse().ToArray() }));
        var bus = new HidReplay();
        Assert.Equal(Failure.Unsupported, (await bus.ReadAsync(receiver)).Error);
        Assert.Empty(bus.Queries);
        Assert.Null(HidCatalog.Match(receiver));
        Assert.False(receiver.PreviewProtocol);
        Assert.False(receiver.ListenOnly);
        Assert.Equal(UsbMatch.IdentificationOnly, receiver.UsbMatch);
        Assert.Null(Node75Check.Select(receiver with { Interfaces = Ports }));
        Assert.Null(Node75Check.Select(receiver with { Interfaces = ports[1..] }));
        Assert.Null(Node75Check.Select(receiver with { Interfaces = [.. ports, ports[0]] }));
        Assert.Null(Node75Check.Select(receiver with { DiscoveryError = Failure.Busy }));
        Assert.Null(Node75Check.Select(receiver with { Key = new("other", LinkKind.Cable) }));
        foreach (var product in NuPhyReceiver.Known.Skip(1).Select(i => i.Product)
            .Append("Node 75 LP Dongle Boot").Append("Node 75 LP").Append("Node 75 LP Dongle "))
            Assert.Null(Node75Check.Select(receiver with { Name = product }));
        foreach (var changed in new[]
        {
            ports[0] with { Revision = 0x0044 }, ports[0] with { Pid = 0x1030 }, ports[0] with { Vid = 0 },
            ports[0] with { HandleKey = "KEYBOARD" }, ports[0] with { HandleKey = "" },
            ports[0] with { Interface = 0 }, ports[0] with { Usage = 6 }, ports[0] with { Page = 0xff00 },
            ports[0] with { InputLength = 64 }, ports[0] with { FeatureLength = 65 },
            ports[0] with { OutputLength = 0 }, ports[0] with { DedicatedReport = 1 }
        })
            Assert.Null(Node75Check.Select(receiver with { Interfaces = [changed, .. ports[1..]] }));
    }

    [Fact]
    public void Node75CandidateRequiresACompleteStatusReportAndNeverUsesModeOrBatteryEchoes()
    {
        var data = new byte[65];
        Convert.FromHexString("00FAFB07000138").CopyTo(data, 0);
        for (var i = 0; i < data.Length; i++)
            Assert.Null(Node75Check.Inspect(data.AsSpan(0, i)).Candidate);
        for (int level = 0; level <= 255; level++)
        {
            data[6] = (byte)level;
            var observed = Node75Check.Inspect(data);
            Assert.Equal(level is >= 1 and <= 100 ? level : (int?)null, observed.Candidate);
        }
        data[6] = 56;
        foreach (var index in new[] { 0, 1, 2, 3, 4, 5, 7, 64 })
        {
            data[index] ^= 0x80;
            Assert.Null(Node75Check.Inspect(data).Candidate);
            data[index] ^= 0x80;
        }
        data[3] = 6;
        data[5] = data[6] = 0;
        Assert.Equal(new Node75Evidence(Node75Result.LinkEvent), Node75Check.Inspect(data));
        foreach (var unrelated in new[] { "00AA04FF1010000000", "00AA05FF2101200000", "00AA0500620120000041" })
        {
            Convert.FromHexString(unrelated).CopyTo(data, 0);
            Assert.Equal(new Node75Evidence(Node75Result.Unrecognized), Node75Check.Inspect(data));
        }
    }

    [Fact]
    public void ANameAloneCannotIdentifyASharedReceiverOrFirmwareUpdater()
    {
        foreach (var variant in new[]
        {
            Raw with { Name = "Node 75 HP Upgrader" },
            Raw with { Name = "Air75 V3" },
            Raw with { Interfaces = Ports[..^1] },
            Raw with { Interfaces = [.. Ports, Ports[0]] },
            Raw with { Interfaces = [.. Ports[..^1], Ports[^1] with { HandleKey = "control" }] },
            Raw with { Interfaces = [.. Ports[..^1], Ports[^1] with { Pid = 0x0730 }] },
            Raw with { Interfaces = [.. Ports[..^1], Ports[^1] with { Revision = 2 }] },
            Raw with { Interfaces = [.. Ports[..^1], Ports[^1] with { Interface = 4 }] }
        })
        {
            var device = HidCatalog.Classify(variant);
            Assert.Equal(LinkKind.Usb, device.Link);
            Assert.Null(device.Label);
            Assert.Null(HidCatalog.Match(device));
        }
    }
}
