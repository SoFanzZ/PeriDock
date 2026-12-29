using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic descriptors and replies only. No USB enumeration or HID handles.
public sealed class DirectStatusTests
{
    private static Endpoint Board(string name = "ATK V75X") => new(new("wired", LinkKind.Usb), name,
        DeviceKind.Keyboard, LinkState.Unknown, Interfaces:
        [
            new("status", 0x320f, 0x5055, 1, 1, 0xff1c, 0x92, 64, 64, 0) { DedicatedReport = 4 },
            new("keyboard", 0x320f, 0x5055, 1, 0, 1, 6, 9, 2, 65),
            new("media", 0x320f, 0x5055, 1, 1, 12, 1, 3, 0, 0)
        ]);

    private static Endpoint V4() => new(new("wired", LinkKind.Usb), "VGN V98Pro V4 8K",
        DeviceKind.Keyboard, LinkState.Unknown, Interfaces:
        [
            new("status", 0x391d, 0x200b, 1, 3, 0xff60, 0x61, 64, 64, 0) { DedicatedReport = 9 },
            new("keyboard", 0x391d, 0x200b, 1, 1, 1, 6, 9, 2, 0),
            new("feature", 0x391d, 0x200b, 1, 3, 0xff00, 1, 0, 0, 64),
            new("other", 0x391d, 0x200b, 1, 2, 0xff00, 1, 0, 0, 6),
            new("mouse", 0x391d, 0x200b, 1, 0, 1, 2, 8, 0, 0)
        ]);

    private static Endpoint M5() => new(new("wired", LinkKind.Usb), "Keychron M5 8K",
        DeviceKind.Mouse, LinkState.Unknown, Interfaces:
        [
            new("status", 0x3434, 0xd048, 1, 4, 0xffc1, 1, 64, 64, 0) { DirectionalReports = new(0xb3, 0xb4) },
            new("pointer", 0x3434, 0xd048, 1, 0, 1, 2, 8, 0, 0),
            new("sibling", 0x3434, 0xd048, 1, 3, 0x008c, 1, 33, 33, 0),
            new("feature", 0x3434, 0xd048, 1, 2, 0xff02, 1, 0, 0, 21)
        ]);

    private static Endpoint Wh80() => new(new("wired", LinkKind.Usb), "NuPhy WH80",
        DeviceKind.Keyboard, LinkState.Unknown, Interfaces:
        [
            new("status", 0x19f5, 0xa011, 0x0116, 1, 1, 0, 65, 65, 0) { DedicatedReport = 0 },
            new("keyboard", 0x19f5, 0xa011, 0x0116, 0, 1, 6, 9, 2, 0),
            new("pointer", 0x19f5, 0xa011, 0x0116, 2, 1, 2, 8, 0, 0),
            new("consumer", 0x19f5, 0xa011, 0x0116, 2, 12, 1, 3, 0, 0),
            new("nkro", 0x19f5, 0xa011, 0x0116, 2, 1, 6, 16, 0, 0),
            new("system", 0x19f5, 0xa011, 0x0116, 2, 1, 0x80, 3, 0, 0),
            new("auxiliary", 0x19f5, 0xa011, 0x0116, 2, 1, 12, 2, 0, 0)
        ]);

    private static StatusRequest SingleOperation(Endpoint device)
    {
        Assert.True(device.AutoReadCandidate);
        Assert.True(device.PreviewProtocol);
        Assert.Equal(BatteryMethod.StatusReport, device.Method);
        var target = HidCatalog.Match(device)!;
        Assert.True(target.AutoReadCandidate);
        Assert.Equal("status", target.Collection.HandleKey);
        Assert.Equal(LinkKind.Cable, target.Link);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Output, request.Exchange);
        Assert.Equal(target.Protocol == HidProtocol.NuPhy ? 65 : 64, request.Payload.Length);
        Assert.Equal(request.Payload.Length, request.ReplyLength);
        Assert.Null(request.FollowUp);
        Assert.False(request.IsReply(request.Payload));
        return request;
    }

    [Fact]
    public async Task Wh80NeedsItsExactCompositeAndOnlyReadsOneBatteryByte()
    {
        var raw = Wh80();
        var ports = raw.Interfaces!;
        var device = HidCatalog.Classify(raw with { Interfaces = [.. ports.Reverse()] }) with { AutomaticRead = true };
        var request = SingleOperation(device);
        Assert.Equal(new byte[] { 0, 0x55, 5, 0, 0x21, 1, 0x20 }, request.Payload[..7]);
        Assert.False(request.Payload.AsSpan(7).ContainsAnyExcept((byte)0));
        var reply = new byte[65];
        new byte[] { 0, 0xaa, 5, 0, 0x5d, 1, 0x20, 0, 0, 60 }.CopyTo(reply, 0);
        Assert.True(request.IsReply(reply));
        var bus = new HidReplay(reply);
        var cell = Assert.Single((await bus.ReadAsync(device)).Cells);
        Assert.Equal(60, cell.Percent);
        Assert.Equal([StatusQuery.Battery], bus.Queries);
        Assert.False(bus.Claimed);

        Assert.False(HidCatalog.Classify(raw with { Name = "WH80" }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Name = "NuPhy WH80 Dongle" }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with
            { Interfaces = [.. ports.Select(port => port with { Revision = 0x0117 })] }).AutoReadCandidate);
        for (int i = 0; i < ports.Count; i++)
        {
            var changed = ports.ToArray();
            changed[i] = changed[i] with { FeatureLength = 1 };
            Assert.False(HidCatalog.Classify(raw with { Interfaces = changed }).AutoReadCandidate);
            changed[i] = ports[(i + 1) % ports.Count] with { HandleKey = "different" };
            Assert.False(HidCatalog.Classify(raw with { Interfaces = changed }).AutoReadCandidate);
        }
    }

    [Theory]
    [InlineData("VGN S99")]
    [InlineData("VGN V98pro")]
    [InlineData("VGN V98pro V2")]
    [InlineData("VGN N75 PRO")]
    [InlineData("VGN VXE75 V2")]
    [InlineData("VGN VXE75")]
    [InlineData("VXE V87")]
    [InlineData("VXE V87 RGB")]
    [InlineData("ATK V75X")]
    public async Task CableKeyboardUsesOnlyItsOwnStatusTag(string name)
    {
        var device = HidCatalog.Classify(Board(name)) with { AutomaticRead = true };
        var request = SingleOperation(device);
        var query = request.Payload;
        bool atk = name == "ATK V75X";
        Assert.Equal(4, query[0]);
        Assert.Equal(atk, (query[1] | query[2]) != 0);
        Assert.Equal(0x1a, query[3]);
        Assert.Equal(atk ? 0 : 6, query[4]);
        Assert.False(query.AsSpan(5).ContainsAnyExcept((byte)0));
        var reply = query.ToArray();
        reply[8] = 63;
        reply[9] = 1;
        Assert.True(request.IsReply(reply));
        var bus = new HidReplay(reply);
        var cell = Assert.Single((await bus.ReadAsync(device)).Cells);
        Assert.Equal(63, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal([StatusQuery.Battery], bus.Queries);
        Assert.False(bus.Claimed);
        for (int i = 0; i < 8; i++)
        {
            reply[i] ^= 1;
            Assert.False(request.IsReply(reply));
            reply[i] ^= 1;
        }
        reply[9] = 2;
        reply[8] = 100;
        Assert.Equal(ChargeState.Unknown, Assert.Single((await new HidReplay(reply).ReadAsync(device)).Cells).Charge);
        reply[3] = 0xff;
        var rejected = await new HidReplay(reply).ReadAsync(device);
        Assert.Equal(Failure.Unsupported, rejected.Error);
        Assert.NotEqual(LinkState.Offline, rejected.State);
        Assert.Empty(rejected.Cells);
    }

    [Fact]
    public void SharedProductsAndUndocumentedCableNamesCannotInheritAutomaticAccess()
    {
        foreach (var name in new[] { "Wireless Gaming Keyboard", "Rainy 75", "VGN S99 Pro", "VGN V98 PRO",
            "VGN V98 PRO 2.4G Dongle", "VGN V98pro V4", "ATK V75X Bootloader" })
            Assert.False(HidCatalog.Classify(Board(name)).AutoReadCandidate);
        Assert.True(HidCatalog.Classify(Board("VGN V98 PRO")).PreviewProtocol);
        foreach (var p in HidCatalog.Profiles.Where(p => p.Protocol is HidProtocol.VgnBoard or
            HidProtocol.CounterBoard or HidProtocol.ByV4 or HidProtocol.Keychron8K && p.Link == LinkKind.Cable))
        {
            if (p.Pid == 0xd09d) { Assert.False(p.AutoReadCandidate); continue; }
            Assert.True(p.AutoReadCandidate);
            Assert.False((p with { Products = [.. p.Products, "alias"] }).AutoReadCandidate);
            Assert.False((p with { Channel = p.Channel with { Interface = null } }).AutoReadCandidate);
            Assert.False((p with { Link = LinkKind.Receiver }).AutoReadCandidate);
            Assert.False((p with { Reports = null }).AutoReadCandidate);
            Assert.False((p with { Protocol = p.Protocol == HidProtocol.VgnBoard
                ? HidProtocol.CounterBoard : HidProtocol.VgnBoard }).AutoReadCandidate);
        }
    }

    [Fact]
    public async Task V4DirectChecksumAndM5DirectionalReportUseOneOutputEach()
    {
        foreach (var raw in new[] { V4(), M5() })
        {
            var device = HidCatalog.Classify(raw) with { AutomaticRead = true };
            var request = SingleOperation(device);
            var reply = request.Payload.ToArray();
            if (device.Kind == DeviceKind.Keyboard)
            {
                Assert.Equal(new byte[] { 9, 0x87, 0, 0, 1, 0, 0 }, reply[..7]);
                Assert.Equal(255, reply.Sum(b => b));
                reply[6] = 2;
                reply[7] = 53;
                reply[^1] -= 55;
            }
            else
            {
                Assert.Equal(new byte[] { 0xb3, 6 }, reply[..2]);
                Assert.False(reply.AsSpan(2).ContainsAnyExcept((byte)0));
                reply[0] = 0xb4;
                reply[20] = 53;
            }
            Assert.True(request.IsReply(reply));
            var bus = new HidReplay(reply);
            Assert.Equal(53, Assert.Single((await bus.ReadAsync(device)).Cells).Percent);
            Assert.Equal([StatusQuery.Battery], bus.Queries);
            Assert.False(bus.Claimed);
        }
    }

    [Fact]
    public async Task MissingOrChangedDescriptorAndSharedInterfacesRevokeAnEarlierGrant()
    {
        foreach (var raw in new[] { Board(), V4(), M5(), Wh80() })
        {
            var device = HidCatalog.Classify(raw) with { AutomaticRead = true };
            var ports = raw.Interfaces!;
            var first = ports[0];
            var wrong = first.DirectionalReports.HasValue ? first with { DirectionalReports = new(0xb5, 0xb6) }
                : first with { DedicatedReport = first.DedicatedReport == 0 ? (byte)1 : (byte)0 };
            foreach (var changed in new Endpoint[]
            {
                device with { Interfaces = [first, .. ports.Skip(2)] },
                device with { Interfaces = first.Vid == 0x320f ? [first] : [first, ports[1]] },
                device with { Interfaces = [wrong, .. ports.Skip(1)] },
                device with { Interfaces = [first with { DedicatedReport = null, DirectionalReports = null }, .. ports.Skip(1)] },
                device with { Interfaces = [.. ports, first with { HandleKey = "shared", Usage = 0x77 }] },
                device with { Interfaces = [first, ports[1] with { HandleKey = first.HandleKey }, .. ports.Skip(2)] },
                device with { Key = new("wired", LinkKind.Receiver, 1, "child") }
            })
            {
                Assert.False(HidCatalog.Classify(changed).AutoReadCandidate);
                var bus = new HidReplay();
                Assert.Equal(Failure.Unsupported, (await bus.ReadAsync(changed)).Error);
                Assert.Empty(bus.Queries);
                Assert.False(bus.Claimed);
            }
        }
    }
}
