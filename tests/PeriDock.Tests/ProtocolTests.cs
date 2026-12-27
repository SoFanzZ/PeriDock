using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ProtocolTests
{
    private static readonly HidInterface Pipe = new("pipe", 0x373B, 0x1303, 0x120, 1, 0xff02, 2, 17, 17, 0);
    private static readonly HidInterface Tag = Pipe with { HandleKey = "tag", Page = 0xff04, InputLength = 0, OutputLength = 0, FeatureLength = 8 };
    private static readonly Endpoint Receiver = new(new("usb-1", LinkKind.Usb), "Wireless mouse 8k dongle-M",
        DeviceKind.Receiver, LinkState.Unknown, Interfaces: [Pipe, Tag]);

    private sealed class Bus(params byte[][] replies) : IStatusTransport
    {
        public List<StatusQuery> Calls { get; } = [];
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls.Add(query);
            return Task.FromResult<ReadOnlyMemory<byte>>(replies[Calls.Count - 1]);
        }
    }

    // Synthetic packets. This is not a hardware capture.
    private static byte[] Frame(byte command, params byte[] data)
    {
        var bytes = new byte[17];
        bytes[0] = 8;
        bytes[1] = command;
        bytes[5] = (byte)data.Length;
        data.CopyTo(bytes, 6);
        bytes[16] = unchecked((byte)(0x55 - bytes.Sum(b => b)));
        return bytes;
    }

    [Fact]
    public async Task NodeReceiverIsAnIdentityOnlyAndUpgradeOrSharedInterfacesNeverTransmit()
    {
        var pipe = new HidInterface("vendor", 0x19F5, 0x2620, 1, 3, 1, 0, 65, 65, 0);
        var dongle = new Endpoint(new("U1", LinkKind.Usb), "Node 75 LP Dongle", DeviceKind.Keyboard,
            LinkState.Unknown, Interfaces: [pipe]);
        var named = HidCatalog.Classify(dongle);
        Assert.Equal(LinkKind.Receiver, named.Link);
        Assert.Equal(Vendor.NuPhy, named.Vendor);
        Assert.Equal(DeviceKind.Keyboard, named.Kind);
        Assert.Equal(1, named.Key.Slot);
        Assert.Null(named.ConfirmedIdentity);
        var bus = new Bus();
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        Assert.False(adapter.Matches(named));
        Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(named, default)).Error);
        foreach (var other in new[]
        {
            dongle with { Name = "Other Keyboard Dongle" },
            dongle with { Name = "Node 75 LP Upgrader", Interfaces = [pipe with { Pid = 0x0730 }] },
            dongle with { Name = "NuPhy Dongle Upgrader", Interfaces = [pipe with { Pid = 0x1020 }] },
            dongle with { Interfaces = [pipe, pipe with { Pid = 0x1030 }] }
        })
        {
            Assert.Equal(LinkKind.Usb, HidCatalog.Classify(other).Link);
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(other, default)).Error);
        }
        Assert.Empty(bus.Calls);
    }

    [Fact]
    public async Task NodeWiredIsAConnectedKeyboardWithoutPermissionToQuery()
    {
        var pipe = new HidInterface("node", 0x19F5, 0x1030, 0x28, 3, 1, 0, 65, 65, 0);
        var keys = pipe with { HandleKey = "keys", Interface = 0, Usage = 6, InputLength = 9, OutputLength = 2 };
        var usb = new Endpoint(new("usb", LinkKind.Usb), "Node 75 LP", DeviceKind.Keyboard,
            LinkState.Unknown, Interfaces: [pipe, keys]);
        var cable = HidCatalog.Classify(usb);
        Assert.Equal(LinkKind.Cable, cable.Link);
        Assert.Equal(LinkState.Online, cable.Connection);
        Assert.Equal("NuPhy Node 75 LP", cable.Label);
        Assert.Null(cable.Key.Slot);
        Assert.False(cable.PreviewProtocol);
        Assert.Null(HidCatalog.Match(cable));
        var bus = new Bus();
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        foreach (var unknown in new[]
        {
            usb with { Name = "Node 75 LP Dongle" }, usb with { Interfaces = [keys, pipe, pipe] },
            usb with { Interfaces = [pipe] }, usb with { Interfaces = [keys] },
            usb with { Interfaces = [keys, pipe with { Interface = 1 }] },
            usb with { Interfaces = [keys with { Revision = 0x29 }, pipe with { Revision = 0x29 }] },
            usb with { Interfaces = [keys with { Pid = 0x0730 }, pipe] },
            usb with { Interfaces = [keys, pipe with { Usage = 6 }] },
            usb with { Interfaces = [keys, pipe with { InputLength = 64 }] },
            usb with { Interfaces = [keys, pipe with { FeatureLength = 65 }] }
        })
        {
            Assert.Equal(LinkKind.Usb, HidCatalog.Classify(unknown).Link);
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(unknown, default)).Error);
        }
        Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(cable, default)).Error);
        Assert.Empty(bus.Calls);
    }

    [Fact]
    public async Task UnknownOrAmbiguousTargetsNeverTransmit()
    {
        var bus = new Bus();
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        foreach (var device in new[]
        {
            Receiver with { Interfaces = [Pipe] }, Receiver with { Interfaces = [Pipe, Pipe, Tag] },
            Receiver with { Name = "Keyboard" }, Receiver with { Interfaces = [Pipe with { Interface = 0 }, Tag] },
            Receiver with { Interfaces = [Pipe with { Page = 1 }, Tag] },
            Receiver with { Interfaces = [Pipe with { OutputLength = 18 }, Tag] },
            Receiver with { Interfaces = [Pipe with { Pid = 0x1304 }, Tag with { Pid = 0x1304 }] },
            Receiver with { Interfaces = [Pipe with { Revision = 0x121 }, Tag with { Revision = 0x121 }] }
        })
        {
            Assert.False(adapter.Matches(device));
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(device, default)).Error);
        }
        Assert.Empty(bus.Calls);
    }

    [Fact]
    public async Task ArcUsbUsesOnlyTheBatteryReportAndNeverCreatesARadioIdentity()
    {
        var arc = Receiver with { Name = "ATK ARC 01  ULTIMATE+", Interfaces =
            [Pipe with { Pid = 0x12F7, Revision = 0x0200 }, Tag with { Pid = 0x12F7, Revision = 0x0200 }] };
        var cable = HidCatalog.Classify(arc);
        Assert.Equal(LinkKind.Cable, cable.Link);
        Assert.Equal(DeviceKind.Mouse, cable.Kind);
        Assert.Equal(Vendor.Atk, cable.Vendor);
        Assert.Null(cable.Key.Slot);
        Assert.Null(cable.ConfirmedIdentity);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(cable));
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        var bus = new Bus(Frame(4, 54, 1), Frame(4, 66, 0), Frame(4, 67), Frame(4, 55, 2));
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        var report = await adapter.ReadAsync(cable, default);
        Assert.Null(report.BindingToken);
        Assert.Equal(54, Assert.Single(report.Cells).Percent);
        Assert.Equal(ChargeState.Charging, report.Cells[0].Charge);
        Assert.Equal(ChargeState.NotCharging, Assert.Single((await adapter.ReadAsync(cable, default)).Cells).Charge);
        Assert.Equal(ChargeState.Unknown, Assert.Single((await adapter.ReadAsync(cable, default)).Cells).Charge);
        Assert.Equal(Failure.InvalidReport, (await adapter.ReadAsync(cable, default)).Error);
        Assert.Equal(4, bus.Calls.Count);
        Assert.All(bus.Calls, command => Assert.Equal(StatusQuery.Battery, command));
    }

    [Fact]
    public async Task ArcUsbRejectsNearMatchesAndAmbiguousPipesBeforeOpeningTransport()
    {
        var pipe = Pipe with { Pid = 0x12F7, Revision = 0x0200 };
        var tag = Tag with { Pid = 0x12F7, Revision = 0x0200 };
        var arc = Receiver with { Name = "ATK ARC 01 ULTIMATE+", Interfaces = [pipe, tag] };
        var bus = new Bus();
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        Assert.True(adapter.Matches(arc));
        foreach (var other in new[]
        {
            arc with { Name = "ATK ARC 01 ULTIMATE" },
            arc with { Interfaces = [pipe with { Pid = 0x11D9 }, tag with { Pid = 0x11D9 }] },
            arc with { Interfaces = [pipe with { Revision = 0x201 }, tag with { Revision = 0x201 }] },
            arc with { Interfaces = [pipe, tag, pipe] }, arc with { Interfaces = [pipe, tag, tag] },
            arc with { Interfaces = [pipe with { InputLength = 16 }, tag] },
            arc with { Interfaces = [pipe with { Interface = 2 }, tag] },
            arc with { Interfaces = [pipe, tag with { FeatureLength = 9 }] },
            arc with { Interfaces = [pipe, Tag] }
        })
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(other, default)).Error);
        Assert.Empty(bus.Calls);
    }

    [Fact]
    public void RequestsHaveOnlyLinkAndBatteryCommands()
    {
        Assert.Equal("080300000000000000000000000000004A", Convert.ToHexString(CompX.Request(StatusQuery.ReceiverLink).Payload));
        Assert.Equal("0804000000000000000000000000000049", Convert.ToHexString(CompX.Request(StatusQuery.Battery).Payload));
        Assert.Throws<DeviceException>(() => CompX.Request((StatusQuery)13));
    }

    [Theory]
    [InlineData(0, Failure.Disconnected)]
    [InlineData(3, Failure.InvalidReport)]
    public async Task DonglePresenceIsNotMousePresence(byte status, Failure expected)
    {
        var bus = new Bus(Frame(3, status));
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        var report = await adapter.ReadAsync(HidCatalog.Classify(Receiver), default);
        Assert.Equal(expected, report.Error);
        Assert.Empty(report.Cells);
        Assert.Equal([StatusQuery.ReceiverLink], bus.Calls);
    }

    [Theory]
    [InlineData(0, 1, Failure.None)]
    [InlineData(0, 0, Failure.Pending)]
    [InlineData(57, 1, Failure.None)]
    [InlineData(100, 0, Failure.None)]
    [InlineData(101, 0, Failure.InvalidReport)]
    [InlineData(50, 2, Failure.InvalidReport)]
    public async Task ChecksBothResponses(byte percent, byte charging, Failure expected)
    {
        var bus = new Bus(Frame(3, 1), Frame(4, percent, charging));
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        var report = await adapter.ReadAsync(HidCatalog.Classify(Receiver), default);
        Assert.Equal(expected, report.Error);
        Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery], bus.Calls);
        if (expected == Failure.None) Assert.Equal(percent, Assert.Single(report.Cells).Percent);
        else Assert.Empty(report.Cells);
    }

    [Fact]
    public void RejectsCorruptionAndTruncation()
    {
        var data = Frame(4, 78, 1);
        for (var i = 0; i < data.Length; i++)
        {
            var broken = (byte[])data.Clone();
            broken[i] ^= 1;
            Assert.Equal(Failure.InvalidReport, CompX.Decode(broken, default).Error);
            Assert.Equal(Failure.InvalidReport, CompX.Decode(data.AsSpan(0, i), default).Error);
        }
    }

    [Theory]
    [InlineData(LinkState.Offline)]
    [InlineData(LinkState.Unknown)]
    public async Task DoesNotRefreshWindowsCacheWhenDisconnected(LinkState state)
    {
        var endpoint = new Endpoint(new("bt", LinkKind.BluetoothLE), "键盘", DeviceKind.Keyboard, state, SystemPercent: 60);
        await using var adapter = new BluetoothAdapter(TimeProvider.System);
        Assert.Empty((await adapter.ReadAsync(endpoint, default)).Cells);
    }

    [Fact]
    public async Task TrueZeroIsNotUnknown()
    {
        var peer = new Endpoint(new("bt", LinkKind.Bluetooth), "耳机", DeviceKind.Headset, LinkState.Online, SystemPercent: 0);
        await using var adapter = new BluetoothAdapter(TimeProvider.System);
        var value = Assert.Single((await adapter.ReadAsync(peer, default)).Cells);
        Assert.Equal(0, value.Percent);
        Assert.Null(value.SampledAt);
    }
}
